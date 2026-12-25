namespace Figma2Pdl
{
    /// <summary>WINCC_CLI_PROFILE=1: prints where the time went (used by figma2pdl.ps1 after a run).</summary>
    public static class Profile
    {
        public static void Report() { CliAnything.WinCC.Utils.Prof.Report(); }
    }
}