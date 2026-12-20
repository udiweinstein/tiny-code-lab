using System;
using System.Linq;
using System.Windows.Forms;

namespace TinyCodeLab
{
    /// <summary>Lets the app have any number of code windows; it exits when the last one is closed.</summary>
    sealed class AppContext : ApplicationContext
    {
        static AppContext instance;
        int open;

        public static void Open(MainForm from)
        {
            var f = new MainForm(from == null, from);
            instance.open++;
            f.FormClosed += (s, e) => { if (--instance.open == 0) instance.ExitThread(); };
            f.Show();
        }

        /// <summary>Closes every window (each may ask about unsaved changes); stops at the first cancel.</summary>
        public static void CloseAll()
        {
            foreach (var f in Application.OpenForms.OfType<MainForm>().ToList())
            {
                f.Close();
                if (!f.IsDisposed) break;
            }
        }

        public AppContext() { instance = this; Open(null); }
    }

    static class EntryPoint
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.ToString(), "Tiny Code Lab");
            Application.Run(new AppContext());
        }
    }
}
