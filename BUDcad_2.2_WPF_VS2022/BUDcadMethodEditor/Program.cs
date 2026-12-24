

// BUDcadMethodEditor — Program.cs
// v58 (реестр п.120, Т6): утилита разработки расчётных методов (.bmethod) для BUDcad.
// Отдельная программа: метод редактируется ТОЛЬКО здесь, затем — новая подгрузка в BUDcad.
using System;
using System.Windows.Forms;

namespace TechScheme.MethodEditor
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MethodEditorForm());
        }
    }
}



