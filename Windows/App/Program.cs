using System;
using System.Windows.Forms;

namespace TinyCodeLab
{
    static class EntryPoint
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => MessageBox.Show(e.Exception.ToString(), "Tiny Code Lab");
            Application.Run(new MainForm());
        }
    }
}
