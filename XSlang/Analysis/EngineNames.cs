using System.Collections.Frozen;

namespace XSlang;

/// <summary>
/// What the engine gives every program with no <c>using</c> and no file declares: the clock, <c>cmd</c>'s commands, the
/// functions that read entities, and the types a look, geometry or a string has. Written here as they would be declared, so an
/// editor can offer them, say what they take and what they are (<c>SpineAbi</c> and <c>SpineBodyLowerer</c> make them; the
/// components and tags are <see cref="Frames.FrameEngine"/>'s). It is read once and never part of a program.
/// </summary>
public static class EngineNames
{
    private const string Source = """
        /// The world's time in seconds.
        float time;
        /// The game's time in seconds: a step's own in a FixedStep, what is shown between two steps in a Frame and a look. The world's time in a program without steps.
        float gameTime;
        /// The seconds since the last frame, or in a FixedStep a step's length.
        float dt;
        /// Where the music is, in beats.
        float beat;
        /// The number of the frame.
        uint frameIndex;
        /// The size of the target in pixels.
        float2 screenSize;
        /// Which of its system's threads this is, from 0: one for each entity, event, relation or number it runs for.
        uint threadIndex;
        /// The surface the pass being drawn draws into: 0 is the screen.
        uint passSurface;
        /// The handle to no entity.
        Entity ENTITY_NONE;
        /// The screen, as a Target.
        Entity FinalFrame;
        /// The commands: each lands when its call ends, before the next call starts.
        Commands cmd;
        /// Memory that lasts for this frame.
        FrameArena frameArena;

        /// Whether an entity has a component or a tag, or was made from a prefab.
        bool has<T>(Entity e) { }
        /// An entity's component, read as a copy.
        T get<T>(Entity e) { }
        /// An entity's component where it is, to write or to read without copying it.
        T* at<T>(Entity e) { }
        /// Writes an entity's component in place.
        void set<T>(Entity e, T value) { }
        /// How many relations of one kind an entity has.
        uint count<T>(Entity e) { }
        /// How many entities have a component or a tag, or were made from a prefab.
        uint Count<T>() { }
        /// An entity's relations of one kind, in the order of their keys.
        FrameSlice<T> relations<T>(Entity e) { }
        /// The living entity with a number.
        Entity entityOf(uint id) { }
        /// Whether an entity is there: not ENTITY_NONE, and not deleted since.
        bool isAlive(Entity e) { }
        /// The entity an entity is a child of; ENTITY_NONE without one.
        Entity parentOf(Entity e) { }
        /// An entity's child by its place, from 0.
        Entity childAt(Entity e, uint index) { }
        /// How many children an entity has.
        uint childCount(Entity e) { }
        /// An entity's place among its parent's children.
        uint childIndex(Entity e) { }
        /// A surface's colour at a place, 0 to 1 both ways.
        float4 sampleSurface(Entity surface, float2 uv) { }
        float4 sampleSurfaceLod(Entity surface, float2 uv, float lod) { }
        /// Writes one pixel of a surface.
        void storeSurface(Entity surface, uint2 pixel, float4 value) { }
        /// A picture's colour at a place, 0 to 1 both ways.
        float4 sampleTexture(uint index, float2 uv, uint sampler = 0) { }
        float4 sampleTextureLod(uint index, float2 uv, float lod, uint sampler = 0) { }
        /// One texel of a picture, with no filtering.
        float4 loadTexture(uint index, int2 texel, int mip = 0) { }
        float4 sampleTextureArray(uint index, float2 uv, uint layer, uint sampler = 0) { }
        float4 sampleTextureArrayLod(uint index, float2 uv, uint layer, float lod, uint sampler = 0) { }

        struct Commands
        {
            /// Makes an entity from a prefab (optional, first), components and tags. A component given replaces the prefab's.
            Entity Spawn(Prefab prefab, Part parts…) { }
            /// Makes an entity as the last child of another.
            Entity SpawnChild(Entity parent, Prefab prefab, Part parts…) { }
            /// Adds components, tags and relations to an entity, or replaces their values.
            void Add(Entity e, Part parts…) { }
            /// Takes components, tags and relations off an entity; a relation goes by its key.
            void Remove(Entity e, Part parts…) { }
            /// Adds a tag if the condition is true, else removes it.
            void Set(Entity e, Tag tag, bool condition) { }
            /// Deletes an entity. Its children stay, each without a parent.
            void Delete(Entity e) { }
            /// Emits an event, which every system that takes it reads this frame.
            void Emit(Event event) { }
            /// Emits an event once some seconds have passed.
            void EmitAfter(float seconds, Event event) { }
            /// Makes an entity the child of another: the last, or at an index.
            void AddChild(Entity parent, Entity child) { }
            void AddChild(Entity parent, Entity child, uint index) { }
            /// Takes a child off its parent.
            void RemoveChild(Entity parent, Entity child) { }
        }

        struct FrameArena
        {
            /// Room for a number of rows, gone when the frame ends.
            FrameSlice<T> alloc(uint count) { }
        }

        struct BufferPool
        {
            /// How many slots it has.
            uint count;
            /// How many rows a slot holds.
            uint rows;
            /// One slot's rows.
            Rows slot(uint slot) { }
            /// Makes room for a number of slots, in time for the next frame.
            void ensure(uint slots) { }
        }

        struct ListPool
        {
            /// How many rows are currently used.
            uint count;
            /// How many rows a slot holds.
            uint rows;
            /// Raw pointer to the backing buffer.
            Rows data;
            /// Appends a row from any number of threads; returns its index, or rows if full (and grows for next frame).
            uint add(T item) { }
            /// Resets the used row count to 0.
            void clear() { }
            /// Sets the used row count directly.
            void setCount(uint count) { }
            /// How many rows are used in slot s.
            uint countOf(uint slot) { }
            /// Appends a row to slot s.
            uint addTo(uint slot, T item) { }
            /// Resets slot s's used row count to 0.
            void clearSlot(uint slot) { }
            /// Sets slot s's used row count directly.
            void setCountOf(uint slot, uint count) { }
            /// One slot's rows.
            Rows slot(uint slot) { }
            /// Makes room for a number of rows, in time for the next frame.
            void ensure(uint rows) { }
        }

        struct SurfacePool
        {
            /// The surface the pool hands out first, the same one every frame.
            Entity claim() { }
            /// One of the pool's surfaces.
            Entity slot(uint slot) { }
        }

        struct Rows { uint count; }

        /// One entity: its number and the generation it was made as.
        struct Entity { uint id; uint gen; }
        /// A string: its characters' code points.
        struct Characters { uint count; uint points[64]; }
        /// Rows that last for this frame.
        struct FrameSlice { uint count; }
        /// The pixel a look colours.
        struct Pixel
        {
            /// Its place from the middle of the rect, in pixels.
            float2 local;
            /// Its place on the rect, 0 to 1 both ways.
            float2 uv;
            /// Its place on the target, 0 to 1 both ways.
            float2 screenUv;
            /// The rect's size in pixels.
            float2 rectSize;
            float3 worldPos;
            float3 normal;
            uint entityId;
            uint primId;
            bool frontFacing;
        }
        /// What is drawn behind a look.
        struct Backdrop
        {
            /// Its colour at a place on the target; a higher lod is a blurrier one.
            float4 sampleLod(float2 uv, float lod) { }
        }
        /// One group of triangles an entity draws.
        struct Meshlet
        {
            /// Which of the entity's meshlets it is.
            uint part;
            /// Which of the workgroup's 32 threads this is.
            uint thread;
            uint entityId;
            /// How many corners and triangles it has.
            void setCounts(uint corners, uint triangles) { }
            /// Places one corner.
            void setCorner(uint index, float4 clip, float2 uv) { }
            void setCorner(uint index, float4 clip, float2 uv, float2 local, float2 rectSize, float3 worldPos, float3 normal) { }
            /// Joins three corners.
            void setTriangle(uint index, uint a, uint b, uint c) { }
        }
        /// One corner of a primitive.
        struct Corner
        {
            /// The corner's number in its primitive.
            uint index;
            /// The primitive's number in its mesh.
            uint primitive;
            /// Puts the corner at a pixel of the target.
            void place(float2 pixel, float2 uv, float2 local, float2 size) { }
            void place(float4 clip, float2 uv, float2 local, float2 size, float3 worldPos, float3 normal) { }
        }
        /// One point of a grid.
        struct GridPoint
        {
            /// Its place on the grid, 0 to 1 both ways.
            float2 uv;
        }
        /// An entity was made this frame.
        struct Spawned { Entity entity; }
        /// An entity was deleted this frame.
        struct Deleted { Entity entity; }
        /// A component was added to an entity this frame.
        struct Added { Entity entity; }
        /// A component was removed from an entity this frame.
        struct Removed { Entity entity; T old; }
        /// A tag was added to an entity this frame.
        struct TagAdded { Entity entity; }
        /// A tag was removed from an entity this frame.
        struct TagRemoved { Entity entity; }
        /// A relation was added to an entity this frame.
        struct RelationAdded { Entity entity; uint key; T value; }
        /// A relation was removed from an entity this frame.
        struct RelationRemoved { Entity entity; uint key; T old; }
        """;

    /// <summary>The functions whose <c>&lt;…&gt;</c> takes a component, a tag or a prefab, and the change events, whose takes what changed.</summary>
    private static readonly FrozenSet<string> OverParts =
        FrozenSet.ToFrozenSet(["has", "get", "at", "Count", "relations", "Added", "Removed", "TagAdded", "TagRemoved", "RelationAdded", "RelationRemoved"]);

    private static readonly Lazy<Declared> Read = new(() => new Declared());

    /// <summary>Every value, function and type, in the order they are declared; not the types no code names (<c>cmd</c>'s own, a pool's).</summary>
    public static IReadOnlyList<Offered> All => Read.Value.Top;

    /// <summary>What a value of a type has: its fields and methods; empty for a type the engine doesn't give.</summary>
    public static IReadOnlyList<Offered> Members(string type) => Read.Value.Members.GetValueOrDefault(type) ?? [];

    /// <summary>Every one of a name: one, or a function's overloads.</summary>
    public static IEnumerable<Offered> Named(string name) => All.Where(offered => offered.Name == name);

    /// <summary>Whether what a name's <c>&lt;…&gt;</c> takes is a component, a tag or a prefab.</summary>
    internal static bool TakesPart(string name) => OverParts.Contains(name);

    /// <summary>Whether what a name's <c>&lt;…&gt;</c> takes is any type: the rows it holds.</summary>
    internal static bool TakesType(string name) => name is "alloc" or "FrameSlice";

    private sealed class Declared
    {
        public List<Offered> Top { get; } = [];
        public Dictionary<string, List<Offered>> Members { get; } = new(StringComparer.Ordinal);

        public Declared()
        {
            Analysis read = Analysis.Scoped([("engine", Source)]);
            foreach (var item in Analysis.Items(read.Files.First()).Where(item => item.HasComponent<Declares>()))
            {
                Offered offered = Offering.Of(item);
                offered = offered with { Generic = TakesPart(offered.Name) || TakesType(offered.Name) };
                if (offered.Name is not ("Commands" or "FrameArena" or "BufferPool" or "SurfacePool" or "Rows"))
                    Top.Add(offered);
                if (TypeBodies.Body(item) is { IsNull: false } body)
                    Members[offered.Name] = [.. body.ChildEntities.Where(child => child.HasComponent<Declares>()).Select(Offering.Of)];
            }
        }
    }
}
