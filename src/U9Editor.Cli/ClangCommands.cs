using System;
using System.IO;
using System.Linq;
using U9.Mods;

/// <summary>u9 clang-build: the clang build of u9.exe in a game folder, as Play > The clang build does it.</summary>
static class ClangCommands
{
    public static int Run(string[] a)
    {
        string root = a[1], what = a.ElementAtOrDefault(2) is { } w && !w.StartsWith("--") ? w : "state";
        bool Has(string option) => a.Contains(option);
        bool windows = Has("--windows") || OperatingSystem.IsWindows() && !Has("--linux");
        var known = new[] { "--windows", "--linux", "--set-u9gl-aside", "--changed-too" };
        if (a.Skip(3).Concat(what == "state" ? a.Skip(2) : Array.Empty<string>()).FirstOrDefault(o => o.StartsWith("--") && !known.Contains(o)) is string odd) throw new ArgumentException($"{odd} is no option of clang-build.");
        if (GamePaths.FindExe(root) == null) throw new InvalidDataException($"{root} has no u9.exe.");
        void Say(System.Collections.Generic.IEnumerable<string> lines) { foreach (var l in lines) Console.WriteLine(l); }
        switch (what)
        {
            case "state":
            {
                var s = ClangBuild.Look(root);
                Console.WriteLine(!s.Installed ? "The clang build is not installed." : $"The clang build is installed: {(s.Version == "" ? "put there by hand" : s.Version)}, for {(s.Windows ? "Windows" : "Linux")}.");
                var (rel, why) = ClangBuild.FromEnvironment().Latest(windows).GetAwaiter().GetResult();
                Console.WriteLine(rel == null ? why : $"Newest release: {rel.Version} ({rel.PackageName}).");
                return 0;
            }
            case "install":
            {
                var build = ClangBuild.FromEnvironment();
                var (rel, why) = build.Latest(windows).GetAwaiter().GetResult();
                if (rel == null) { Console.Error.WriteLine(why); return 1; }
                if (windows) Console.WriteLine("The Windows version is a beta: it was tested in Wine only.");
                Say(build.Install(root, rel, windows, Has("--set-u9gl-aside")).GetAwaiter().GetResult());
                Console.WriteLine($"Installed {rel.Version}. Start it in the game folder with {(windows ? ClangPatch.ResultName : "./u9linux " + ClangPatch.Name)}.");
                return 0;
            }
            case "remove":
                Say(ClangBuild.Remove(root, Has("--changed-too")));
                Console.WriteLine("The clang build is taken away. Saved games and mods are still there.");
                return 0;
            default: throw new ArgumentException($"clang-build knows state, install and remove, not {what}.");
        }
    }
}
