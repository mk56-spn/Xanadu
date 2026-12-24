using System.Collections.Generic;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The statements that write a Doll 1 system's row back: an <c>inout</c> column in place, an <c>out</c> column through
/// its setter, and a relation row's value but for its key (a relation's key only changes by add and remove). They run
/// at the end of the body and before every <c>return</c> in it (<see cref="SpineReturns"/>).
/// </summary>
internal static class SpineWriteBack
{
    public static string Of(SpineDoll1System sys, SpineSlots slots)
    {
        List<string> parts = [];
        if (sys.Domain is RelationDomain relation)
            parts.Add(SpineRelations.Leave(relation, slots).Trim());
        if (sys.Domain is EntityDomain domain)
        {
            bool filtered = domain.Where is not null;
            foreach (Column col in domain.Columns)
                if (col.Access is Access.Out or Access.InOut && slots.Components.FirstOrDefault(c => c.Name == col.Type) is { } written)
                {
                    string mark = "";
                    if (col.Access == Access.InOut && slots.Indexes.FirstOrDefault(s => s.ComponentKind == written.Kind) is { } indexed)
                    {
                        string compare = written.Index == ComponentIndexKind.Link
                            ? $"_spineAt_{col.Type}(_eid)->{written.IndexField}.id != {col.Name}.{written.IndexField}.id"
                            : $"_spineAt_{col.Type}(_eid)->{written.IndexField} != {col.Name}.{written.IndexField}";
                        mark = $"if ({compare}) _spineIndexMark_{indexed.Name}(); ";
                    }
                    if (col.Access == Access.InOut && written.Watched)
                    {
                        string at = filtered ? $"_spineAt_{col.Type}({domain.Entity})" : $"({col.Type}*)(_spineColumn(_arch, {SpineLink.Component(written.Name)}) + uint64_t(_row) * _spineStride_{col.Type})";
                        string place = filtered ? "_spinePlaceOf(_eid)" : "_spineRowHere(_arch, _row)";
                        parts.Add($"{mark}{{ {col.Type}* _was = {at}; if (_spineDiffer_{col.Type}(*_was, {col.Name})) {{ *_was = {col.Name}; _spineWrote_{col.Type}({place}); }} }}");
                        continue;
                    }
                    parts.Add(col.Access == Access.InOut
                        ? mark + (filtered
                            ? $"*_spineAt_{col.Type}({domain.Entity}) = {col.Name};"
                            : $"*({col.Type}*)(_spineColumn(_arch, {SpineLink.Component(written.Name)}) + uint64_t(_row) * _spineStride_{col.Type}) = {col.Name};")
                        : $"_spineSet_{col.Type}({domain.Entity}, {col.Name});");
                }
        }
        return string.Join(" ", parts);
    }
}
