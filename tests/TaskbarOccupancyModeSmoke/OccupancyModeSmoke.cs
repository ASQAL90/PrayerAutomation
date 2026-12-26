internal static class OccupancyModeSmoke
{
    private static int Main()
    {
        var cases = new (string Name, string[] Args, bool DpiReady, bool SampleFails, bool StartAllBackFails,
            bool ReportFails, int Exit, int Sample, int StartAllBack, int Reports, int Cleanup, int Browser)[]
        {
            ("occupancy success", ["--occupancy", "--seconds", "5"], true, false, false, false, 0, 1, 0, 1, 0, 0),
            ("occupancy sampler exception", ["--occupancy"], true, true, false, false, 2, 1, 0, 1, 0, 0),
            ("occupancy report write exception", ["--occupancy"], true, false, false, true, 2, 1, 0, 1, 0, 0),
            ("occupancy DPI unavailable", ["--occupancy"], false, false, false, false, 2, 0, 0, 1, 0, 0),
            ("occupancy --no-open", ["--occupancy", "--no-open"], true, false, false, false, 0, 1, 0, 1, 0, 0),
            ("startallback success", ["--startallback", "--seconds", "5"], true, false, false, false, 0, 0, 1, 1, 0, 0),
            ("startallback default duration", ["--startallback"], true, false, false, false, 0, 0, 1, 1, 0, 0),
            ("startallback sampler exception", ["--startallback", "--seconds", "5"], true, false, true, false, 2, 0, 1, 1, 0, 0),
            ("startallback report write exception", ["--startallback", "--seconds", "5"], true, false, false, true, 2, 0, 1, 1, 0, 0),
            ("startallback DPI unavailable", ["--startallback"], false, false, false, false, 2, 0, 0, 1, 0, 0),
            ("startallback --no-open", ["--startallback", "--seconds", "5", "--no-open"], true, false, false, false, 0, 0, 1, 1, 0, 0),
            ("occupancy and startallback conflict", ["--occupancy", "--startallback"], true, false, false, false, 2, 0, 0, 0, 0, 0),
            ("interactive keeps cleanup and browser", [], false, false, false, false, 2, 0, 0, 1, 2, 1),
            ("interactive --no-open keeps cleanup", ["--no-open"], false, false, false, false, 2, 0, 0, 1, 2, 0),
            ("invalid args do not start", ["--invalid"], true, false, false, false, 2, 0, 0, 0, 0, 0),
            ("seconds without read-only mode", ["--seconds", "5"], true, false, false, false, 2, 0, 0, 0, 0, 0),
        };

        int passed = 0;
        foreach (var test in cases)
        {
            Fixture.Reset(test.DpiReady, test.SampleFails, test.ReportFails, test.StartAllBackFails);
            int exit = Program.Main(test.Args);
            var actual = (exit, Fixture.Samples, Fixture.StartAllBackSamples, Fixture.Reports,
                Fixture.KeyCleanupCalls, Fixture.BrowserCalls);
            var expected = (test.Exit, test.Sample, test.StartAllBack, test.Reports, test.Cleanup, test.Browser);
            if (actual == expected)
            {
                passed++;
                Console.WriteLine($"PASS: {test.Name}");
            }
            else
            {
                Console.Error.WriteLine($"FAIL: {test.Name}; (exit, samples, startallback, writes, key cleanup, browser): expected {expected}, actual {actual}");
            }
        }
        Console.WriteLine($"{passed}/{cases.Length} cases passed (no desktop calls).");
        return passed == cases.Length ? 0 : 1;
    }
}
