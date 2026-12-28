// Command line side of the map editor: reads maps from the installed game and writes .fbmod files.
// It never writes to the game folder.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Frosty.Core;
using FrostySdk;
using FrostySdk.Interfaces;
using FrostySdk.IO;
using FrostySdk.Managers;

static class Program
{
    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length < 4) { Console.WriteLine("Usage:\n  ModTool maps   <frosty> <game> <out.json>\n  ModTool import <frosty> <game> <level name> <out folder> [bare]\n  ModTool export <frosty> <game> <imported folder> <edits.json> <out.fbmod>\n  ModTool planets <frosty> <game> <imported folder> <out.fbmod> <edits.json> [more edits.json]\n  ModTool newmaps <frosty> <game> <plan.json> <out.fbmod>\n  ModTool feature <frosty> <game> <tool> <args...>"); return 2; }
        string frosty = Path.GetFullPath(args[1]);
        var rest = args.Skip(3).Select((a, i) => (args[0] == "import" && i != 1) || args[0] == "survey" || args[0] == "feature" ? a : Path.GetFullPath(a)).ToArray();
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            if (name == "EbxClasses") name = "StarWarsIISDK";
            return new[] { "", "ThirdParty", "Profiles", "Plugins" }.Select(d => Path.Combine(frosty, d, name + ".dll")).Where(File.Exists).Select(Assembly.LoadFrom).FirstOrDefault();
        };
        Directory.SetCurrentDirectory(frosty); // Frosty finds its native libraries and cache relative to this
        try { Run(args[0], args[2], rest); return 0; }
        catch (Exception e)
        {
            while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
            Console.WriteLine("ERROR " + e.Message.Replace("\r", " ").Replace("\n", " "));
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    // Developer check: edits random objects in every static collision file and verifies the result. part = "0/2" does half.
    static void Survey(string part)
    {
        int ok = 0, locked = 0, bad = 0, moved = 0, index = 0; var split = part.Split('/').Select(int.Parse).ToArray(); var random = new Random(5);
        foreach (var r in Game.Am.EnumerateRes((uint)ResourceType.HavokPhysicsData).Where(r => r.Name.EndsWith("staticmodelgroup_physics_win32")).OrderBy(r => r.Name).ToList())
        {
            if (index++ % split[1] != split[0]) continue;
            try
            {
                byte[] data = Game.ReadAll(Game.Am.GetRes(r)); Havok a = new Havok(data, r.ResMeta), b = new Havok(data, r.ResMeta); if (a.Extra) { locked++; continue; }
                a.Apply(new Dictionary<int, Mat>()); a.Check(b, new Dictionary<int, Mat>()); a = new Havok(data, r.ResMeta);
                var edits = new Dictionary<int, Mat>();
                for (int k = 0; k < 12; k++)
                {
                    int i = random.Next(a.Count); var v = b.Get(i).V; double turn = random.NextDouble() * 6.28; float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn), z = k % 4 == 3 ? 0.01f : 0.5f + (float)random.NextDouble();
                    var m = new Mat(v[0] * z, v[1] * z, v[2] * z, v[3] * z, v[4] * z, v[5] * z, v[6] * z, v[7] * z, v[8] * z, 0, 0, 0).Then(new Mat(c, 0, -s, 0, 1, 0, s, 0, c, v[9] + random.Next(-300, 300), v[10] + random.Next(-20, 60), v[11] + random.Next(-300, 300)));
                    edits[i] = m;
                }
                a.Apply(edits); a.Check(b, edits); ok++; moved += edits.Count;
            }
            catch (Exception e) { bad++; Console.WriteLine(r.Name + ": " + e.Message); }
        }
        Console.WriteLine($"Files passed: {ok}, locked: {locked}, failed: {bad}, objects moved: {moved}");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run(string command, string game, string[] a)
    {
        Game.Open(game);
        if (command == "maps") Maps.List(a[0]);
        else if (command == "import") new Importer(a[0], a[1], a.Length > 2 && a[2] == "bare").Run();
        else if (command == "export") new Exporter(a[0], a[1], a[2]).Run();
        else if (command == "planets") Exporter.Together(a[0], a.Skip(2), a[1]);
        else if (command == "newmaps") NewMaps.Run(a[0], a[1]);
        else if (command == "feature") (Feature.All.FirstOrDefault(f => f.Key == a[0]) ?? throw new Exception("Unknown tool: " + a[0])).Command(a.Skip(1).ToArray());
        else if (command == "survey") Survey(a[0]);
        else throw new Exception("Unknown command: " + command);
    }
}

static class Game
{
    sealed class Log : ILogger
    {
        // Only speaks up while Frosty indexes the game: the first time, and after an update of the game. That takes minutes.
        int last = -1;
        void ILogger.Log(string text, params object[] vars)
        {
            if (text.StartsWith("Loading Data From")) Progress(2, "Preparing the game's files. Only the first time, this takes several minutes");
            else if (text.StartsWith("Initial load - Indexing data") && vars.Length > 0 && vars[0] is int n && n != last) Progress(2, $"Preparing the game's files. Only the first time, this takes several minutes ({last = n}%)");
        }
        public void LogWarning(string text, params object[] vars) { }
        public void LogError(string text, params object[] vars) => Console.Error.WriteLine(vars.Length > 0 ? string.Format(text, vars) : text);
    }

    public static AssetManager Am => App.AssetManager;
    public static void Progress(int percent, string text) { Console.WriteLine($"PROGRESS {percent} {text}"); Console.Out.Flush(); }

    public static void Open(string game)
    {
        if (!File.Exists(Path.Combine(game, "starwarsbattlefrontii.exe"))) throw new Exception("Battlefront II was not found in " + game);
        Progress(2, "Opening the game files");
        App.Logger = new Log();
        ProfilesLibrary.Initialize(new Profile[0]);
        if (!ProfilesLibrary.Initialize("starwarsbattlefrontii")) throw new Exception("Battlefront II profile not found.");
        TypeLibrary.Initialize(); FieldOrder.Keep();
        App.PluginManager = new PluginManager(App.Logger, PluginManagerType.Editor);
        // Frosty expects settings to be loaded. Give it empty ones in memory, never the user's own file.
        typeof(Config).GetProperty("Current").SetValue(null, Activator.CreateInstance(typeof(Config), true));
        App.FileSystem = new FileSystem(game);
        foreach (var s in ProfilesLibrary.Sources) App.FileSystem.AddSource(s.Path, s.SubDirs);
        App.FileSystem.Initialize(null);
        App.ResourceManager = new ResourceManager(App.FileSystem); App.ResourceManager.Initialize();
        App.AssetManager = new AssetManager(App.FileSystem, App.ResourceManager); App.AssetManager.SetLogger(App.Logger); App.AssetManager.Initialize(true, null);
    }

    public static EbxAsset Load(string name) => Am.GetEbx(Am.GetEbxEntry(name) ?? throw new Exception("Not in the game: " + name), true);
    public static EbxAssetEntry Target(dynamic pointer) => pointer.Type == PointerRefType.External ? Am.GetEbxEntry((Guid)pointer.External.FileGuid) : null;
    public static bool Has(object o, string property) => o.GetType().GetProperty(property) != null;
    public static byte[] ReadAll(Stream s) { using (var r = new NativeReader(s)) return r.ReadToEnd(); }

    public static byte[] Bytes(EbxAsset asset)
    {
        var ms = new MemoryStream();
        using (var w = EbxBaseWriter.CreateWriter(ms, EbxWriteFlags.None, true)) w.WriteAsset(asset);
        return ms.ToArray();
    }
}

// Affine transform in the game's layout: right, up, forward, position.
struct Mat
{
    public float[] V;
    public Mat(params float[] v) { V = v; }
    public static readonly Mat Identity = new Mat(1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0);

    public static Mat From(dynamic t) => new Mat((float)t.right.x, (float)t.right.y, (float)t.right.z, (float)t.up.x, (float)t.up.y, (float)t.up.z, (float)t.forward.x, (float)t.forward.y, (float)t.forward.z, (float)t.trans.x, (float)t.trans.y, (float)t.trans.z);

    // This first, then b.
    public Mat Then(Mat b)
    {
        var o = new float[12];
        for (int r = 0; r < 4; r++) for (int c = 0; c < 3; c++)
            o[r * 3 + c] = V[r * 3] * b.V[c] + V[r * 3 + 1] * b.V[3 + c] + V[r * 3 + 2] * b.V[6 + c] + (r == 3 ? b.V[9 + c] : 0);
        return new Mat(o);
    }

    public Mat Inverse()
    {
        double a = V[0], b = V[1], c = V[2], d = V[3], e = V[4], f = V[5], g = V[6], h = V[7], i = V[8];
        double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        if (Math.Abs(det) < 1e-12) throw new Exception("An object has no size.");
        var o = new[] { (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det, (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det, (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det };
        var r = new float[12];
        for (int k = 0; k < 9; k++) r[k] = (float)o[k];
        for (int k = 0; k < 3; k++) r[9 + k] = (float)-(V[9] * o[k] + V[10] * o[3 + k] + V[11] * o[6 + k]);
        return new Mat(r);
    }

    public (float x, float y, float z) Point(float x, float y, float z) => (x * V[0] + y * V[3] + z * V[6] + V[9], x * V[1] + y * V[4] + z * V[7] + V[10], x * V[2] + y * V[5] + z * V[8] + V[11]);

    public void WriteTo(dynamic t)
    {
        dynamic r = t.right, u = t.up, f = t.forward, p = t.trans;
        r.x = V[0]; r.y = V[1]; r.z = V[2]; u.x = V[3]; u.y = V[4]; u.z = V[5]; f.x = V[6]; f.y = V[7]; f.z = V[8]; p.x = V[9]; p.y = V[10]; p.z = V[11];
        t.right = r; t.up = u; t.forward = f; t.trans = p;
    }
}
