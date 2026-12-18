using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using ExcelDna.Integration;
using ExcelDna.Integration.CustomUI;
using Meridian.UI;

namespace Meridian
{
    /// <summary>WinForms shell that hosts the WPF view inside the Excel task pane.</summary>
    [ComVisible(true)]
    public sealed class PaneHost : UserControl
    {
        public PaneHost()
        {
            Dock = DockStyle.Fill;
            try
            {
                var host = new ElementHost { Dock = DockStyle.Fill, Child = new MeridianView() };
                Controls.Add(host);
            }
            catch (System.Exception ex)
            {
                Diag.Log(ex);
                Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Text = "Meridian could not start its pane:\r\n\r\n" + ex });
            }
        }
    }

    internal static class Diag
    {
        public static void Log(System.Exception ex)
        {
            try
            {
                var dir = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), "Meridian");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "error.log"), System.DateTime.Now + "\r\n" + ex + "\r\n\r\n");
            }
            catch { }
        }
    }

    public sealed class AddInLifecycle : IExcelAddIn
    {
        public void AutoOpen() { }
        public void AutoClose() { }
    }

    [ComVisible(true)]
    public sealed class MeridianRibbon : ExcelRibbon
    {
        private static CustomTaskPane _pane;
        private IRibbonUI _ui;

        public override string GetCustomUI(string ribbonId)
        {
            return @"
<customUI xmlns='http://schemas.microsoft.com/office/2009/07/customui' onLoad='OnLoad'>
  <ribbon>
    <tabs>
      <tab id='meridianTab' label='Meridian'>
        <group id='meridianGroup' label='EPM data'>
          <toggleButton id='paneBtn' label='Open Meridian' size='large' imageMso='TableDrawTable'
                        getPressed='GetPanePressed' onAction='OnTogglePane'
                        screentip='Show or hide the Meridian pane'
                        supertip='Pick an environment, cube and members, then pull the data into this workbook.'/>
        </group>
      </tab>
    </tabs>
  </ribbon>
</customUI>";
        }

        public void OnLoad(IRibbonUI ui) { _ui = ui; }

        public bool GetPanePressed(IRibbonControl control) => _pane != null && _pane.Visible;

        public void OnTogglePane(IRibbonControl control, bool pressed)
        {
            try
            {
                if (_pane == null)
                {
                    _pane = CustomTaskPaneFactory.CreateCustomTaskPane(typeof(PaneHost), "Meridian");
                    _pane.DockPosition = MsoCTPDockPosition.msoCTPDockPositionRight;
                    _pane.Width = 380;
                }
                _pane.Visible = pressed;
            }
            catch (System.Exception ex)
            {
                Diag.Log(ex);
                MessageBox.Show("Meridian could not open its pane:\n\n" + ex, "Meridian");
            }
        }
    }
}
