using System;
using WaveLoop.ClipEditor.Tests;

// Runs the same checks as Tests/Editor without Unity. Build: Tools~/wavtest/run.sh
public static class Program
{
    public static int Main()
    {
        int failed = 0, passed = 0;
        void Run(string name, Action a)
        {
            try { a(); passed++; }
            catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
        foreach (var c in WavChecks.Cases())
        {
            Run("trim " + c, () => WavChecks.Trim(c));
            Run("norm " + c, () => WavChecks.Normalize(c));
            Run("mono " + c, () => WavChecks.Mono(c));
        }
        Run("waterfall", WavChecks.Waterfall);
        Run("garbage", WavChecks.Garbage);
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
