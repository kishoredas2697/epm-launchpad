using System.Drawing;
using WinForms = System.Windows.Forms;

namespace EpmLaunchpad.Services;

/// <summary>Tray icon: left click = quick launch, right click = menu.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly App _app;

    public TrayIcon(App app)
    {
        _app = app;
        _menu = new WinForms.ContextMenuStrip
        {
            Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkColors()),
            BackColor = Color.FromArgb(0x2B, 0x2D, 0x30),
            ForeColor = Color.FromArgb(0xDF, 0xE1, 0xE5),
            ShowImageMargin = false
        };
        _menu.Opening += (_, _) => Build();

        using var s = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
        _icon = new WinForms.NotifyIcon
        {
            Icon = new Icon(s),
            Text = "EPM Launchpad",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != WinForms.MouseButtons.Left) return;
            if (App.Settings.TrayClickLaunches) _app.QuickLaunch();
            else _app.ShowMain();
        };
        _icon.BalloonTipClicked += (_, _) => _app.ShowMain();
    }

    private void Build()
    {
        _menu.Items.Clear();
        var s = App.Settings;
        Add(_menu.Items, $"Quick launch ad hoc    {s.QuickLaunchHotkey}", () => _app.QuickLaunch(), bold: true);

        if (s.Recent.Count > 0)
        {
            var recent = new WinForms.ToolStripMenuItem("Recent");
            foreach (var r in s.Recent)
            {
                var env = s.FindEnv(r.EnvId);
                if (env == null) continue;
                var label = $"{env.Name} · {r.App}.{r.Cube}" + (s.FindTemplate(r.TemplateId) is { } t ? $" · {t.Name}" : "");
                var rr = r;
                Add(recent.DropDownItems, label, () => _app.QuickLaunch(new LaunchSpec
                {
                    EnvId = rr.EnvId, App = rr.App, Cube = rr.Cube, TemplateId = rr.TemplateId, PovId = rr.PovId, Explicit = true
                }));
            }
            Style(recent);
            _menu.Items.Add(recent);
        }

        if (s.Environments.Count > 0)
        {
            var envs = new WinForms.ToolStripMenuItem("Launch for environment");
            foreach (var e in s.Environments)
            {
                var item = new WinForms.ToolStripMenuItem(e.Name);
                Style(item);
                foreach (var a in e.Apps)
                    foreach (var c in a.Cubes)
                    {
                        var (envId, app, cube) = (e.Id, a.Name, c.Name);
                        Add(item.DropDownItems, $"{a.Name}.{c.Name}", () => _app.QuickLaunch(new LaunchSpec { EnvId = envId, App = app, Cube = cube, Explicit = true }));
                    }
                if (item.DropDownItems.Count == 0)
                {
                    var id = e.Id;
                    item.Click += (_, _) => _app.QuickLaunch(new LaunchSpec { EnvId = id, Explicit = true });
                }
                envs.DropDownItems.Add(item);
            }
            Style(envs);
            _menu.Items.Add(envs);
        }

        _menu.Items.Add(new WinForms.ToolStripSeparator());
        Add(_menu.Items, "Open EPM Launchpad", _app.ShowMain);
        Add(_menu.Items, "Settings", _app.ShowSettings);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        Add(_menu.Items, "Exit", _app.ExitApp);
    }

    private static void Add(WinForms.ToolStripItemCollection items, string text, Action onClick, bool bold = false)
    {
        var mi = new WinForms.ToolStripMenuItem(text);
        Style(mi);
        if (bold) mi.Font = new Font(mi.Font, FontStyle.Bold);
        mi.Click += (_, _) => onClick();
        items.Add(mi);
    }

    private static void Style(WinForms.ToolStripMenuItem mi)
    {
        mi.ForeColor = Color.FromArgb(0xDF, 0xE1, 0xE5);
        mi.BackColor = Color.FromArgb(0x2B, 0x2D, 0x30);
        if (mi.DropDown is WinForms.ToolStripDropDownMenu dd)
        {
            dd.ShowImageMargin = false;
            dd.BackColor = Color.FromArgb(0x2B, 0x2D, 0x30);
            dd.Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkColors());
        }
    }

    public void Balloon(string title, string text, bool error)
    {
        _icon.ShowBalloonTip(3500, title, text, error ? WinForms.ToolTipIcon.Error : WinForms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    private sealed class DarkColors : WinForms.ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(0x2B, 0x2D, 0x30);
        private static readonly Color Hover = Color.FromArgb(0x2E, 0x43, 0x6E);
        private static readonly Color Line = Color.FromArgb(0x39, 0x3B, 0x40);
        public override Color ToolStripDropDownBackground => Bg;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => Hover;
        public override Color MenuItemPressedGradientEnd => Hover;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => Line;
    }
}
