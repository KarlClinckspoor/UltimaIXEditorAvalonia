using System;
using System.IO;
using System.Linq;
using U9Editor.Core;

/// <summary>Conversations of the Linux port, as text files.</summary>
static class ConversationCommands
{
    /// <summary>conversation FILE...: the mistakes of each; 1 when one of them cannot be used.</summary>
    public static int Check(string[] a)
    {
        var names = new TalkNames();
        foreach (var f in a.Skip(1)) names.AddFrom(File.ReadAllText(f));
        int bad = 0;
        foreach (var f in a.Skip(1))
        {
            var c = TalkFile.Read(File.ReadAllText(f), names);
            foreach (var p in c.Problems) Console.WriteLine($"{Path.GetFileName(f)}:{p.Line}: {(p.Warning ? "warning: " : "")}{p.Message}");
            if (!c.Usable) bad++;
            else if (!c.NamesOnly) Console.WriteLine($"{Path.GetFileName(f)}: {c.Name}, {c.Steps.Count} steps, {c.Keys().Count()} texts");
        }
        return bad > 0 ? 1 : 0;
    }
}
