// Entry point for the LRC editor.
namespace LrcEditor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // These calls match what the generated ApplicationConfiguration.Initialize() does. Some editors do not run
        // the Windows Forms source generator, and then report that ApplicationConfiguration does not exist.
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        AltKeyRelease.Watch();
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}
