using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;

internal static class Program
{
    private const string Package = "nadena.dev.modular-avatar.resonite";
    private const string Version = "0.0.49";
    private const string UnityVersion = "2022.3.22f1";
    private const string Original = "E58D053A4180519F7C8671904369BCAB081F98D7414C155804DEEE1D9900EE85";
    private const string Symbols = "BC706FBFE0A0180FFA7F78B476CB3FDA27CFFEECACADFE71EDB9438538844C28";
    private const string Assets = "F9F8441E362C2BE55D8FA89C98A522B12EF20A3C1AFDBF227488BD63A65849C5";
    private const string Cecil = "08C6330D04769C1EB10422AE1EDC2EE4D99361DD42846CFD83606C2962B44873";
    private const string Patched = "34037BDD43583D472C88761DA37F213B243F8700F8E25AAB0259A568D3144C31";
    private const string PatchedSymbols = "FC59A699D0DFE40733A5D288E1129BCE748F1C706DB0F4AE78A73610BB0D1F82";
    private const string Legacy = "9CDCAAF782AFD7316A41D1C2C3820BC1CA74F6DE76BAE83C066650D04A3C58B6";
    private const string LegacySymbols = "58531C90263C015D2BF45FE6A43C4F34D7334AEE987747ACF78A86D9EB761548";

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 4 || args[0] is not ("check" or "check-restore" or "apply" or "restore"))
                throw new ArgumentException("Expected check|check-restore|apply|restore, project, Resonite directory and Unity version.");
            Console.WriteLine(Run(args[0], Path.GetFullPath(args[1]), args[2], args[3]));
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // Reject junctions even in intermediate folders. Never follow a package
    // manager's link to a shared installation or to another project's backup.
    private static string Local(string root, params string[] parts)
    {
        var path = root;
        foreach (var part in parts)
        {
            path = Path.Combine(path, part);
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked path: " + path);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    private static string ReadVersion(string manifest)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = document.RootElement;
        if (root.GetProperty("name").GetString() != Package)
            throw new InvalidDataException("Unexpected package name.");
        return root.GetProperty("version").GetString();
    }

    // Inspect metadata without executing an unrecognized version. Absence of the
    // old call alone is insufficient evidence that the new dense API is in use.
    private static bool UsesDenseApi(byte[] dll)
    {
        using var stream = new MemoryStream(dll);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var dense = false;
        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference) continue;
            var type = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            if (metadata.GetString(type.Namespace) != "Elements.Assets" || metadata.GetString(type.Name) != "MeshX") continue;
            if (metadata.GetString(member.Name) == "AddBlendShape") return false;
            if (metadata.GetString(member.Name) == "AddDenseBlendShape") dense = true;
        }
        return dense;
    }

    private static bool LoadEngine(string engine, out byte[] assets, out byte[] cecil)
    {
        assets = cecil = null;
        if (!Path.IsPathFullyQualified(engine)) return false;
        var build = Path.Combine(engine, "Build.version");
        var assetsFile = Path.Combine(engine, "Elements.Assets.dll");
        var cecilFile = Path.Combine(engine, "Mono.Cecil.dll");
        if (!File.Exists(build) || File.ReadAllText(build).Trim() != "2026.12.24.1224" ||
            !File.Exists(assetsFile) || !File.Exists(cecilFile)) return false;
        assets = File.ReadAllBytes(assetsFile);
        cecil = File.ReadAllBytes(cecilFile);
        return Hash(assets) == Assets && Hash(cecil) == Cecil;
    }

    private static string Run(string action, string root, string engine, string unity)
    {
        var package = Local(root, "Packages", Package);
        var manifest = Local(package, "package.json");
        if (!File.Exists(manifest)) return "Missing";
        var version = ReadVersion(manifest);
        var directory = Local(package, "ResoPuppet~");
        var dll = Local(directory, "Puppeteer.dll");
        var pdb = Local(directory, "Puppeteer.pdb");
        if (!File.Exists(dll)) return "UnknownFiles";
        // Serialize write operations across Editor instances. Diagnostics never
        // create a lock file or alter the package.
        using var exclusion = action is "check" or "check-restore" ? null :
            new FileStream(Local(root, ".usaturn-puppeteer.lock"), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        var binary = File.ReadAllBytes(dll);
        if (version != Version) return UsesDenseApi(binary) ? "NotNeeded" : "UnsupportedPackage";
        if (!File.Exists(pdb)) return "UnknownFiles";
        var debug = File.ReadAllBytes(pdb);
        var current = (Hash(binary), Hash(debug));
        if (current == (Legacy, LegacySymbols)) return "Legacy";
        if (current != (Original, Symbols) && current != (Patched, PatchedSymbols) &&
            current != (Original, PatchedSymbols) && current != (Patched, Symbols)) return "UnknownFiles";

        var backup = Local(root, "UserSettings", "Usaturn", "Puppeteer", Version);
        var oldDll = Local(backup, "Puppeteer.dll");
        var oldPdb = Local(backup, "Puppeteer.pdb");
        bool ValidBackup() => File.Exists(oldDll) && File.Exists(oldPdb) &&
            Hash(File.ReadAllBytes(oldDll)) == Original && Hash(File.ReadAllBytes(oldPdb)) == Symbols;
        if (current != (Original, Symbols))
        {
            if (!ValidBackup()) return "InvalidBackup";
            if (action != "restore")
            {
                if (current != (Patched, PatchedSymbols)) return "Interrupted";
                if (action == "check-restore") return "Applied";
                return unity == UnityVersion && LoadEngine(engine, out _, out _) ? "Applied" : "AppliedChanged";
            }
            ReplacePair(File.ReadAllBytes(oldDll), File.ReadAllBytes(oldPdb), (Original, Symbols));
            return "Restored";
        }

        if (action is "restore" or "check-restore") return "Original";
        if (unity != UnityVersion) return "UnsupportedUnity";
        if (!LoadEngine(engine, out var assets, out var cecil)) return "UnsupportedEngine";
        if (Directory.Exists(backup) && !ValidBackup()) return "InvalidBackup";
        if (action == "check") return "Ready";

        // This dependency is not bundled. Load only the exact bytes we checked,
        // and only when generating a patch. Restore works without Resonite.
        using var library = new MemoryStream(cecil);
        AssemblyLoadContext.Default.LoadFromStream(library);
        var patched = BlendShapePatch.Convert(binary, debug, assets);
        if ((Hash(patched.dll), Hash(patched.pdb)) != (Patched, PatchedSymbols))
            throw new InvalidDataException($"Unexpected patch output: {Hash(patched.dll)} {Hash(patched.pdb)}");
        if (!ValidBackup())
        {
            // Publish a complete backup in one rename, never a partial pair.
            var staging = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(staging);
            var stagedDll = Path.Combine(staging, "Puppeteer.dll");
            var stagedPdb = Path.Combine(staging, "Puppeteer.pdb");
            try
            {
                File.WriteAllBytes(stagedDll, binary);
                File.WriteAllBytes(stagedPdb, debug);
                Directory.Move(staging, backup);
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    File.Delete(stagedDll);
                    File.Delete(stagedPdb);
                    Directory.Delete(staging);
                }
            }
            if (!ValidBackup()) return "InvalidBackup";
        }
        ReplacePair(patched.dll, patched.pdb, (Patched, PatchedSymbols));
        return "Applied";

        void ReplacePair(byte[] nextBinary, byte[] nextDebug, (string, string) expected)
        {
            if ((Hash(nextBinary), Hash(nextDebug)) != expected || ReadVersion(manifest) != Version)
                throw new InvalidDataException("Package or backup changed.");
            // Install symbols first, executable last. Only roll back our own writes.
            var wroteDebug = false;
            var wroteBinary = false;
            try
            {
                Replace(pdb, current.Item2, nextDebug);
                wroteDebug = true;
                Replace(dll, current.Item1, nextBinary);
                wroteBinary = true;
                if ((Hash(File.ReadAllBytes(dll)), Hash(File.ReadAllBytes(pdb))) != expected)
                    throw new IOException("Verification failed.");
            }
            catch
            {
                if (wroteBinary) Replace(dll, expected.Item1, binary);
                if (wroteDebug) Replace(pdb, expected.Item2, debug);
                throw;
            }
        }
    }

    private static void Replace(string path, string before, byte[] data)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            if (Hash(File.ReadAllBytes(path)) != before) throw new IOException("File changed: " + path);
            File.Replace(temporary, path, null);
        }
        finally { File.Delete(temporary); }
    }
}
