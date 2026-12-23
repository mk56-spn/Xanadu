using System.Text;
using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// Lowers <see cref="DeliveryItem"/> (<c>delivery Name { … }</c>) and <see cref="RequestItem"/>
/// (<c>request Name { … } answer { … }</c>) into inboxes, acknowledgement/request outboxes, scratch state buffers,
/// accessor structs (<c>Name.arrived</c>, <c>Name.answered</c>, <c>Name.pending</c>, <c>Name.send(…)</c>, field
/// accessors), and before-frame steps.
/// </summary>
internal static class FrameDeliveries
{
    public const string HeadPrefix = "_spineDelivHead_";
    public const string InPrefix = "_spineDelivIn_";
    public const string AckPrefix = "_spineDelivAck_";
    public const string ReqOutPrefix = "_spineReqOut_";

    public static void Declare(
        FrameModule module,
        Action<FrameModule, Item> generate,
        Func<FrameModule, string, Span> append,
        Action<FrameModule, string, int, string> slang,
        Action<FrameModule, string, int, string, string, bool> buffer)
    {
        string Code(string? written) => written is null ? "" : FrameAliases.Blanked(module, written).Trim();

        foreach (DeliveryItem d in module.File.Items.OfType<DeliveryItem>())
            EmitDelivery(module, d.Name, d.Line, d.Fields, Code, generate, append, slang, buffer);

        foreach (RequestItem r in module.File.Items.OfType<RequestItem>())
            EmitRequest(module, r, Code, generate, append, slang, buffer);
    }

    public static void Steps(FrameProgram program, Action<FrameModule, string, string, int, SpineStart?> once)
    {
        foreach (FrameModule module in program.Modules)
        {
            foreach (DeliveryItem d in module.File.Items.OfType<DeliveryItem>())
            {
                string head = HeadPrefix + d.Name, state = $"_spineDelivState_{d.Name}", ack = AckPrefix + d.Name;
                string body =
                    $" uint _arr = 0u; if ({head}.count > 0u) {{ uint _seq = {head}[0].x; if (_seq != 0u && _seq != {state}[0].x) {{ {state}[0].x = _seq; _arr = 1u; }} }}" +
                    $" {state}[0].y = _arr; {ack}[0] = {state}[0].x;";
                once(module, $"_spineDelivStep_{d.Name}", body, d.Line, null);
            }

            foreach (RequestItem r in module.File.Items.OfType<RequestItem>())
            {
                string head = HeadPrefix + r.Name, state = $"_spineDelivState_{r.Name}", ack = AckPrefix + r.Name;
                string reqState = $"_spineReqState_{r.Name}", reqOut = ReqOutPrefix + r.Name;
                string body =
                    $" uint _ans = 0u; uint _want = {reqState}[0].seq;" +
                    $" if (_want != 0u && {head}.count > 0u) {{ uint _got = {head}[0].x; if (_got == _want && _got != {state}[0].x) {{ {state}[0].x = _got; _ans = 1u; }} }}" +
                    $" {state}[0].y = _ans; {ack}[0] = {state}[0].x; {reqOut}[0] = {reqState}[0];";
                once(module, $"_spineReqStep_{r.Name}", body, r.Line, null);
            }
        }
    }

    private static void EmitDelivery(
        FrameModule module,
        string name,
        int line,
        IReadOnlyList<DeliveryField> fields,
        Func<string?, string> code,
        Action<FrameModule, Item> generate,
        Func<FrameModule, string, Span> append,
        Action<FrameModule, string, int, string> slang,
        Action<FrameModule, string, int, string, string, bool> buffer)
    {
        EmitAnswerChannels(module, name, line, fields, code, generate, append, buffer);
        var sb = new StringBuilder();
        AppendAnswerFields(sb, name, fields, code);
        sb.Append($"struct _SpineDeliv_{name} {{");
        sb.Append($" property bool arrived {{ get {{ return _spineDelivState_{name}[0].y != 0u; }} }}");
        AppendFieldProperties(sb, name, fields, code);
        sb.Append($" }}; static const _SpineDeliv_{name} {name} = {{}};");
        slang(module, name, line, sb.ToString());
    }

    private static void EmitRequest(
        FrameModule module,
        RequestItem r,
        Func<string?, string> code,
        Action<FrameModule, Item> generate,
        Func<FrameModule, string, Span> append,
        Action<FrameModule, string, int, string> slang,
        Action<FrameModule, string, int, string, string, bool> buffer)
    {
        EmitAnswerChannels(module, r.Name, r.Line, r.AnswerFields, code, generate, append, buffer);

        string reqType = $"_SpineReq_{r.Name}";
        string reqState = $"_spineReqState_{r.Name}";
        string reqOut = ReqOutPrefix + r.Name;
        var reqStruct = new StringBuilder($"struct {reqType} {{ uint seq;");
        foreach (DeliveryField f in r.RequestFields)
            reqStruct.Append($" {code(f.Type)} {f.Name}{(f.Size is null ? "" : $"[{code(f.Size)}]")};");
        reqStruct.Append(" };");
        slang(module, reqType, r.Line, reqStruct.ToString());

        buffer(module, reqState, r.Line, reqType, "1", false);
        generate(module, new OutboxItem(append(module, $"// {reqOut}"), r.Line, reqType, reqOut, "1"));

        var sb = new StringBuilder();
        AppendAnswerFields(sb, r.Name, r.AnswerFields, code);
        sb.Append($"struct _SpineReqWrap_{r.Name} {{");
        sb.Append($" property bool answered {{ get {{ return _spineDelivState_{r.Name}[0].y != 0u; }} }}");
        sb.Append($" property bool arrived {{ get {{ return _spineDelivState_{r.Name}[0].y != 0u; }} }}");
        sb.Append($" property bool pending {{ get {{ return {reqState}[0].seq != _spineDelivState_{r.Name}[0].x; }} }}");
        string sendParams = string.Join(", ", r.RequestFields.Select(f => $"{code(f.Type)} _{f.Name}{(f.Size is null ? "" : $"[{code(f.Size)}]")}"));
        sb.Append($" void send({sendParams}) {{ uint _s = {reqState}[0].seq + 1u; {reqType} _r = ({reqType})0; _r.seq = _s;");
        foreach (DeliveryField f in r.RequestFields)
            sb.Append($" _r.{f.Name} = _{f.Name};");
        sb.Append($" {reqState}[0] = _r; {reqOut}[0] = _r; }}");
        AppendFieldProperties(sb, r.Name, r.AnswerFields, code);
        sb.Append($" }}; static const _SpineReqWrap_{r.Name} {r.Name} = {{}};");
        slang(module, r.Name, r.Line, sb.ToString());
    }

    private static void EmitAnswerChannels(
        FrameModule module,
        string name,
        int line,
        IReadOnlyList<DeliveryField> fields,
        Func<string?, string> code,
        Action<FrameModule, Item> generate,
        Func<FrameModule, string, Span> append,
        Action<FrameModule, string, int, string, string, bool> buffer)
    {
        string head = HeadPrefix + name, ack = AckPrefix + name, state = $"_spineDelivState_{name}";
        generate(module, new InboxItem(append(module, $"// {head}"), line, "uint4", head, "1"));
        foreach (DeliveryField f in fields)
        {
            string inbox = $"{InPrefix}{name}_{f.Name}";
            generate(module, new InboxItem(append(module, $"// {inbox}"), line, code(f.Type), inbox, f.Size is null ? "1" : code(f.Size)));
        }
        generate(module, new OutboxItem(append(module, $"// {ack}"), line, "uint", ack, "1"));
        buffer(module, state, line, "uint2", "1", true);
    }

    private static void AppendAnswerFields(StringBuilder sb, string name, IReadOnlyList<DeliveryField> fields, Func<string?, string> code)
    {
        foreach (DeliveryField f in fields)
        {
            if (f.Size is null)
                continue;
            string type = code(f.Type), inbox = $"{InPrefix}{name}_{f.Name}";
            sb.Append($"struct _SpineDelivField_{name}_{f.Name} {{");
            sb.Append($" property uint count {{ get {{ return _spineCount_{inbox}(); }} }}");
            sb.Append($" property {type}* data {{ get {{ return {inbox}; }} }}");
            sb.Append($" __subscript(uint i) -> {type} {{ get {{ return {inbox}[i]; }} }}");
            sb.Append(" }; ");
        }
    }

    private static void AppendFieldProperties(StringBuilder sb, string name, IReadOnlyList<DeliveryField> fields, Func<string?, string> code)
    {
        foreach (DeliveryField f in fields)
        {
            string type = code(f.Type), inbox = $"{InPrefix}{name}_{f.Name}";
            if (f.Size is null)
                sb.Append($" property {type} {f.Name} {{ get {{ return {inbox}[0]; }} }}");
            else
                sb.Append($" property _SpineDelivField_{name}_{f.Name} {f.Name} {{ get {{ _SpineDelivField_{name}_{f.Name} _f = {{}}; return _f; }} }}");
        }
    }
}
