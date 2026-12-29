namespace OtoShelf;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ErrorReporting.ShowUnhandledError(e.Exception, canContinue: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
                ErrorReporting.ShowUnhandledError(exception, canContinue: false);
            else
                AppLog.Write(AppLogCategories.Unhandled, null, e.ExceptionObject?.ToString());
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Write(AppLogCategories.UnobservedTask, e.Exception);
            e.SetObserved();
        };

        using var mainForm = new MainForm();
        Application.Run(mainForm);
    }
}
