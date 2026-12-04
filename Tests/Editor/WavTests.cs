using System.Collections.Generic;
using NUnit.Framework;

namespace WaveLoop.ClipEditor.Tests
{
    public class WavTests
    {
        private static IEnumerable<WavChecks.Case> Cases() => WavChecks.Cases();

        [TestCaseSource(nameof(Cases))] public void Trim(WavChecks.Case c) => WavChecks.Trim(c);
        [TestCaseSource(nameof(Cases))] public void Normalize(WavChecks.Case c) => WavChecks.Normalize(c);
        [TestCaseSource(nameof(Cases))] public void Mono(WavChecks.Case c) => WavChecks.Mono(c);
        [Test] public void Waterfall() => WavChecks.Waterfall();
        [Test] public void Garbage() => WavChecks.Garbage();
    }
}
