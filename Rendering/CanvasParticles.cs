using System.Collections.Generic;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using Xanadu.Core.Particles;
using Xanadu.Core.Rendering;
using Xanadu.Rendering.Passes;
using Xanadu.Ui.Systems.Canvas;
using Color = Xanadu.Core.Maths.Color;

namespace Xanadu.Rendering;

/// <summary>One particle as the GPU keeps it (<c>Particle</c> in <c>Assets/Shaders/Engine/particles/particles.slang</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuParticle
{
    public float X, Y, Vx, Vy;
    public float Age, Lifespan, Damping, Angle;
    public float R, G, B, A;
    public float Size, Effect, Cell, Cells;
}

/// <summary>One triangle corner of a shaped particle mesh (<c>MeshCorner</c> in <c>particles.slang</c>).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuParticleMeshCorner
{
    public float X, Y, U, V;
    public float R, G, B, A;
}

/// <summary>
/// The particles one canvas item draws: a ring of slots in its own <c>Assets/Shaders/Engine/particles</c>
/// graph material. A burst writes the next slots through <see cref="HostLists.Write{T}"/>, cutting off
/// the oldest particles if the ring is full.
/// </summary>
internal sealed class ParticleField : IDisposable
{
    public const uint Capacity = 8192;
    public const string StackPath = "Assets/Shaders/Engine/particles";

    private static int _nextId;

    private readonly GpuParticle[] _staging = new GpuParticle[Capacity];
    private readonly List<CanvasVertex> _meshVerts = [];
    private readonly List<GpuParticleMeshCorner> _meshCorners = [];
    private uint _head;
    private int _meshHash;
    private bool _meshSynced;

    /// <summary>The graph material that simulates and draws this field.</summary>
    public CanvasMaterial Material { get; }

    /// <summary>Seconds until every particle in the ring has died; the field neither steps nor draws past it.</summary>
    public float Remaining;

    /// <summary>The note strip the field's glyph particles show; 0 for none yet.</summary>
    public ulong Strip;

    /// <summary>How many cells the strip has, set by whoever emits glyphs into the field.</summary>
    public int StripCells = 1;

    /// <summary>The effect table version last uploaded to <see cref="Material"/>.</summary>
    public int EffectsVersion = -1;

    /// <summary>The texture and triangle count of a shaped particle mesh (<see cref="CanvasItem.ParticleMesh"/>).</summary>
    public ulong MeshTexture { get; private set; }
    public int MeshTris { get; private set; }

    public bool Live => Remaining > 0f;
    public bool Disposed { get; private set; }

    public ParticleField()
    {
        int id = System.Threading.Interlocked.Increment(ref _nextId);
        Material = new CanvasMaterial(StackPath, instance: $"particles#{id}");
    }

    public void Add(ReadOnlySpan<ParticleSeed> seeds, int effect)
    {
        int count = Math.Min(seeds.Length, (int)Capacity);
        uint start = _head;
        for (int i = 0; i < count; i++)
        {
            ref readonly ParticleSeed seed = ref seeds[i];
            _staging[_head] = new GpuParticle
            {
                X = seed.Position.X, Y = seed.Position.Y,
                Vx = seed.Velocity.X, Vy = seed.Velocity.Y,
                Age = -seed.Delay, Lifespan = seed.Lifespan, Damping = seed.Damping, Angle = seed.Angle,
                R = seed.Color.R, G = seed.Color.G, B = seed.Color.B, A = seed.Color.A,
                Size = seed.Size, Effect = effect, Cell = seed.Cell, Cells = StripCells,
            };
            Remaining = MathF.Max(Remaining, seed.Delay + seed.Lifespan);
            _head = (_head + 1) % Capacity;
        }

        // Write the new slots into the graph's particle list, split where they wrap round the end of the ring.
        uint first = (uint)Math.Min(count, (int)(Capacity - start));
        Material.Lists.Write<GpuParticle>("particles", (int)start, _staging.AsSpan((int)start, (int)first));
        if (count > first)
            Material.Lists.Write<GpuParticle>("particles", 0, _staging.AsSpan(0, count - (int)first));
    }

    /// <summary>Cuts the item's primitives into item-space triangles for <see cref="CanvasItem.ParticleMesh"/>.</summary>
    public void SyncMesh(CanvasItem item)
    {
        var hash = new HashCode();
        hash.AddBytes(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(item.Primitives)));
        int content = hash.ToHashCode();
        if (_meshSynced && _meshHash == content)
            return;

        _meshSynced = true;
        _meshHash = content;
        _meshVerts.Clear();
        _meshCorners.Clear();

        int points = 0;
        ulong texture = item.Primitives.Count > 0 ? item.Primitives[0].Texture : 0;
        for (int i = 0; i < item.Primitives.Count; i++)
            item.Primitives[i].Tessellate(_meshVerts, Transform2D.Identity, Colors.White, ref points, 1, 1);

        int count = _meshVerts.Count - _meshVerts.Count % 3;
        for (int i = 0; i < count; i++)
        {
            CanvasVertex v = _meshVerts[i];
            _meshCorners.Add(new GpuParticleMeshCorner
            {
                X = v.X, Y = v.Y, U = v.U, V = v.V,
                R = v.R, G = v.G, B = v.B, A = v.A,
            });
        }

        MeshTexture = texture;
        MeshTris = count / 3;
        if (count > 0)
        {
            Material.Lists.Size("meshCorners", count);
            Material.Lists.Set<GpuParticleMeshCorner>("meshCorners", CollectionsMarshal.AsSpan(_meshCorners));
        }
    }

    /// <summary>Sets the per-draw uniforms for this frame's step.</summary>
    public void SetDraw(Transform2D transform, Color modulate, int meshTris)
    {
        Material.Set("pOrigin", new Vector4(transform.Origin.X, transform.Origin.Y, 0, 0));
        Material.Set("pAxes", new Vector4(transform.X.X, transform.X.Y, transform.Y.X, transform.Y.Y));
        Material.Set("pModulate", new Vector4(modulate.R, modulate.G, modulate.B, modulate.A));
        Material.Set("meshTris", meshTris);
    }

    public void Dispose() => Disposed = true;
}

/// <summary>
/// The host's <see cref="IParticleServer"/> (Docs/render-graph.md):
/// bursts land in the <see cref="ParticleField"/> of the canvas item they were emitted into;
/// once a frame every live field's <c>Assets/Shaders/Engine/particles</c> graph simulates and
/// compacts live particle indices via <see cref="GraphRunner.RunHosted"/>, and draws via normal
/// graph exits (<c>quad</c> or <c>mesh</c>, GPU-counted indirect).
/// </summary>
internal sealed class CanvasParticles : IParticleServer, IDisposable
{
    private const int Samples = 32;
    private const int RowSize = 1 + Samples * 2;
    private const int MaxEffects = 128;

    private readonly CanvasTree _tree;
    private readonly Vector4[] _rows = new Vector4[MaxEffects * RowSize];
    private readonly Dictionary<XpfParticle, (int Row, int Version)> _effectRows = new(ReferenceEqualityComparer.Instance);
    private readonly List<ParticleField> _fields = [];
    private int _rowsVersion;
    private int _usedRows;

    public CanvasParticles(CanvasTree tree)
    {
        _tree = tree;
        ParticleLibrary.Changed += DropEffects;
    }

    /// <summary>Fields stepped in the last frame, for the debug line.</summary>
    public int LastLiveFields { get; private set; }

    public void Emit(Handle item, XpfParticle effect, ReadOnlySpan<ParticleSeed> seeds, Handle strip = default, int cells = 1)
    {
        if (seeds.IsEmpty || _tree.Item(item) is not { } canvasItem)
            return;

        if (canvasItem.Particles is not { } field)
        {
            field = new ParticleField();
            canvasItem.Particles = field;
            canvasItem.Touch();
        }

        if (!_fields.Contains(field))
            _fields.Add(field);
        if (strip.Id != 0)
        {
            field.Strip = strip.Id;
            field.StripCells = Math.Max(1, cells);
        }

        field.Add(seeds, Row(effect));
    }

    /// <summary>Runs every live field's particle graph on by <paramref name="dt"/> seconds and forgets disposed ones.</summary>
    public void Step(CommandBuffer commands, GraphRunner graphs, float dt)
    {
        for (int i = _fields.Count - 1; i >= 0; i--)
        {
            if (!_fields[i].Disposed)
                continue;
            graphs.Forget(_fields[i].Material);
            _fields.RemoveAt(i);
        }

        LastLiveFields = 0;
        int effectLen = Math.Max(1, _usedRows) * RowSize;
        foreach (ParticleField field in _fields)
        {
            if (!field.Live)
                continue;

            LastLiveFields++;
            field.Remaining -= dt;
            if (field.EffectsVersion != _rowsVersion)
            {
                field.Material.Lists.Size("effects", effectLen);
                field.Material.Lists.Set<Vector4>("effects", _rows.AsSpan(0, effectLen));
                field.EffectsVersion = _rowsVersion;
            }

            graphs.RunHosted(commands, field.Material);
        }
    }

    /// <summary>The effect's row in the table, sampled the first time it is emitted and again after it was edited in place.</summary>
    private int Row(XpfParticle effect)
    {
        int row;
        if (_effectRows.TryGetValue(effect, out (int Row, int Version) known))
        {
            if (known.Version == effect.Version)
                return known.Row;
            row = known.Row;
        }
        else
        {
            if (_effectRows.Count == MaxEffects)
                _effectRows.Clear();
            row = _effectRows.Count;
        }

        _effectRows[effect] = (row, effect.Version);
        _usedRows = Math.Max(_usedRows, row + 1);
        int start = row * RowSize;
        _rows[start] = new Vector4(effect.Gravity.X, effect.Gravity.Y, 0, 0);
        for (int i = 0; i < Samples; i++)
        {
            float t = i / (float)(Samples - 1);
            Color ramp = ParticleSpawn.Ramp(effect, t);
            _rows[start + 1 + i] = new Vector4(ramp.R, ramp.G, ramp.B, ramp.A);
            _rows[start + 1 + Samples + i] = new Vector4(ParticleSpawn.Scale(effect, t), 0, 0, 0);
        }

        _rowsVersion++;
        return row;
    }

    private void DropEffects() => _effectRows.Clear();

    public void Dispose()
    {
        ParticleLibrary.Changed -= DropEffects;
        foreach (ParticleField field in _fields)
            field.Dispose();
    }
}
