using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class BlendShapePatch
{
    // Keep paths out of the PE debug directory. The same inputs must produce the
    // same pair in every project so restore never needs to trust a local manifest.
    internal static (byte[] dll, byte[] pdb) Convert(byte[] dll, byte[] pdb, byte[] assets)
    {
        using var input = new MemoryStream(dll);
        using var symbols = new MemoryStream(pdb);
        using var api = new MemoryStream(assets);
        using var module = ModuleDefinition.ReadModule(input, new ReaderParameters
        {
            ReadSymbols = true, SymbolStream = symbols, SymbolReaderProvider = new PortablePdbReaderProvider()
        });
        using var engine = ModuleDefinition.ReadModule(api);
        var method = module.GetType("nadena.dev.resonity.remote.puppeteer.rpc.MeshTranslator")
            .Methods.Single(m => m.Name == "ToMeshX");
        var scope = module.AssemblyReferences.Single(r => r.Name == "Elements.Assets");

        TypeReference ReplaceLocal(string name)
        {
            var dense = engine.GetType("Elements.Assets.Dense" + name);
            if (!dense.IsPublic || dense.BaseType.FullName != "Elements.Assets." + name)
                throw new InvalidDataException("Unexpected type: " + name);
            var replacement = new TypeReference(dense.Namespace, dense.Name, module, scope);
            method.Body.Variables.Single(v => v.VariableType.FullName == dense.BaseType.FullName)
                .VariableType = replacement;
            return replacement;
        }

        var shape = ReplaceLocal("BlendShape");
        var frame = ReplaceLocal("BlendShapeFrame");

        void ReplaceCall(string type, string name, TypeReference owner, string target, TypeReference result)
        {
            var instruction = method.Body.Instructions.Single(i => i.Operand is MethodReference m &&
                m.DeclaringType.FullName == "Elements.Assets." + type && m.Name == name);
            var old = (MethodReference)instruction.Operand;
            var call = new MethodReference(target, result ?? old.ReturnType, owner ?? old.DeclaringType)
            {
                HasThis = old.HasThis
            };
            foreach (var parameter in old.Parameters)
                call.Parameters.Add(new ParameterDefinition(parameter.ParameterType));
            if (engine.GetType(call.DeclaringType.FullName).Methods.Count(m =>
                    m.IsPublic && !m.IsStatic && m.FullName == call.FullName) != 1)
                throw new InvalidDataException("Missing API: " + call.FullName);
            instruction.Operand = call;
        }

        ReplaceCall("MeshX", "AddBlendShape", null, "AddDenseBlendShape", shape);
        ReplaceCall("BlendShape", "AddFrame", shape, "AddFrame", frame);
        foreach (var name in new[] { "SetPositionDeltas", "SetNormalDeltas", "SetTangentDeltas" })
            ReplaceCall("BlendShapeFrame", name, frame, name, null);

        using var output = new MemoryStream();
        using var debug = new MemoryStream();
        module.Write(output, new WriterParameters
        {
            DeterministicMvid = true, WriteSymbols = true,
            SymbolWriterProvider = new PortablePdbWriterProvider(), SymbolStream = debug
        });
        return (output.ToArray(), debug.ToArray());
    }
}
