using System;
using System.Threading;
using System.Windows.Forms;

namespace Debloater
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                AppLog.Write("CRASH (UI): " + e.Exception);
                MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "Debloater",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                AppLog.Write("CRASH (fatal): " + e.ExceptionObject);
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += delegate(object s, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e)
            {
                AppLog.Write("CRASH (background task): " + e.Exception);
                e.SetObserved();
            };
            AppLog.Write("===== Debloater started (" + Environment.OSVersion + ")");
            Application.Run(new MainForm());
        }
    }
}
