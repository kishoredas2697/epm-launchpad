using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Meridian.Core;

namespace Meridian.UI
{
    /// <summary>The task pane: environment badge, cube picker, dimension cards with member chips, and refresh.</summary>
    public sealed class MeridianView : UserControl
    {
        private enum Axis { Pov, Rows, Cols }

        private sealed class DimState
        {
            public string Name;
            public Axis Axis = Axis.Pov;
            public List<string> Members = new List<string>();
        }

        private readonly AppSettings _settings = SettingsStore.Load();
        private readonly ResourceDictionary _res = new ResourceDictionary();
        private readonly Dictionary<string, List<MemberInfo>> _memberCache = new Dictionary<string, List<MemberInfo>>();
        private readonly List<DimState> _dims = new List<DimState>();

        private PlanningClient _client;
        private EpmEnvironment _env;
        private CancellationTokenSource _cts;
        private bool _loadingCombos;

        private Border _badge;
        private TextBlock _badgeText;
        private ComboBox _envBox, _appBox, _cubeBox;
        private StackPanel _dimPanel;
        private TextBlock _status;
        private ProgressBar _progress;
        private Button _refresh, _cancel;
        private CheckBox _suppress, _newSheet;
        private Grid _overlay;
        private Button _themeBtn;

        public MeridianView()
        {
            Theme.Apply(_res, _settings.DarkTheme);
            _res.MergedDictionaries.Add(Theme.Styles());
            Resources = _res;
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Text");
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12.5;
            MinWidth = 300;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = BuildHeader();
            Grid.SetRow(header, 0); root.Children.Add(header);
            var conn = BuildConnection();
            Grid.SetRow(conn, 1); root.Children.Add(conn);

            _dimPanel = new StackPanel { Margin = new Thickness(12, 4, 12, 12) };
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _dimPanel };
            Grid.SetRow(scroll, 2); root.Children.Add(scroll);

            var footer = BuildFooter();
            Grid.SetRow(footer, 3); root.Children.Add(footer);

            _overlay = new Grid { Visibility = Visibility.Collapsed };
            _overlay.SetResourceReference(Panel.BackgroundProperty, "Bg");
            Grid.SetRowSpan(_overlay, 4); root.Children.Add(_overlay);

            Content = root;
            ShowEmptyHint();
            LoadEnvironments();
        }

        // ---------- layout ----------

        private UIElement BuildHeader()
        {
            var g = new Grid { Margin = new Thickness(12, 12, 12, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel();
            var title = new TextBlock { Text = "Meridian", FontSize = 20, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            var sub = new TextBlock { Text = "EPM data, straight into Excel", FontSize = 11.5 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            left.Children.Add(title); left.Children.Add(sub);
            g.Children.Add(left);

            _themeBtn = IconButton(_settings.DarkTheme ? "☀" : "☾", "Switch dark / light", OnToggleTheme);
            Grid.SetColumn(_themeBtn, 1); g.Children.Add(_themeBtn);
            var gear = IconButton("⚙", "Environments", (s, e) => ShowEnvEditor(_env));
            gear.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(gear, 2); g.Children.Add(gear);
            return g;
        }

        private UIElement BuildConnection()
        {
            var p = new StackPanel { Margin = new Thickness(12, 4, 12, 8) };

            _badge = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
            _badgeText = new TextBlock { FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
            _badge.Child = _badgeText;
            p.Children.Add(_badge);

            _envBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            _envBox.SelectionChanged += async (s, e) => { if (!_loadingCombos) await OnEnvChanged(); };
            _appBox = new ComboBox { Margin = new Thickness(0, 0, 0, 6) };
            _appBox.SelectionChanged += async (s, e) => { if (!_loadingCombos) await OnAppChanged(); };
            _cubeBox = new ComboBox();
            _cubeBox.SelectionChanged += async (s, e) => { if (!_loadingCombos) await OnCubeChanged(); };
            p.Children.Add(Labeled("Environment", _envBox));
            p.Children.Add(Labeled("Application", _appBox));
            p.Children.Add(Labeled("Cube", _cubeBox));
            return p;
        }

        private UIElement BuildFooter()
        {
            var b = new Border { Padding = new Thickness(12), BorderThickness = new Thickness(0, 1, 0, 0) };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            b.SetResourceReference(Border.BackgroundProperty, "Surface");
            var p = new StackPanel();

            _suppress = new CheckBox { Content = "Hide empty rows and columns", IsChecked = _settings.SuppressMissing };
            _newSheet = new CheckBox { Content = "Write to a new sheet (otherwise at the active cell)", IsChecked = _settings.NewSheet };
            p.Children.Add(_suppress); p.Children.Add(_newSheet);

            var row = new Grid { Margin = new Thickness(0, 8, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _refresh = new Button { Content = "Refresh data", Style = (Style)_res.MergedDictionaries[0]["Primary"], IsEnabled = false };
            _refresh.Click += async (s, e) => await OnRefresh();
            _cancel = new Button { Content = "Cancel", Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
            _cancel.Click += (s, e) => _cts?.Cancel();
            Grid.SetColumn(_cancel, 1);
            row.Children.Add(_refresh); row.Children.Add(_cancel);
            p.Children.Add(row);

            _progress = new ProgressBar { Height = 4, IsIndeterminate = true, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 6) };
            _progress.SetResourceReference(ForegroundProperty, "Accent");
            p.Children.Add(_progress);

            _status = new TextBlock { Text = "Pick an environment to begin.", TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
            _status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            p.Children.Add(_status);
            b.Child = p;
            return b;
        }

        private FrameworkElement Labeled(string label, UIElement control)
        {
            var sp = new StackPanel();
            var t = new TextBlock { Text = label, FontSize = 11, Margin = new Thickness(2, 0, 0, 2) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            sp.Children.Add(t); sp.Children.Add(control);
            return sp;
        }

        private Button IconButton(string glyph, string tip, RoutedEventHandler click)
        {
            var b = new Button { Content = glyph, ToolTip = tip, Padding = new Thickness(9, 4, 9, 4), FontSize = 14 };
            b.Click += click;
            return b;
        }

        private void SetStatus(string text, string brushKey = "Muted")
        {
            _status.Text = text;
            _status.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        }

        // ---------- environments ----------

        private void LoadEnvironments()
        {
            _loadingCombos = true;
            _envBox.ItemsSource = null;
            _envBox.ItemsSource = _settings.Environments;
            var pick = _settings.Environments.FirstOrDefault(e => e.Id == _settings.LastEnvId) ?? _settings.Environments.FirstOrDefault();
            _envBox.SelectedItem = pick;
            _loadingCombos = false;
            if (pick == null) { SetStatus("No environment yet. Click the gear to add one, or import from EPM Launchpad."); ShowEnvEditor(null); }
            else _ = OnEnvChanged();
        }

        private void UpdateBadge()
        {
            if (_env == null) { _badge.Visibility = Visibility.Collapsed; return; }
            _badge.Visibility = Visibility.Visible;
            _badge.Background = new SolidColorBrush(_env.IsProd ? Color.FromRgb(0xD9, 0x2D, 0x34) : string.Equals(_env.Kind, "Test", StringComparison.OrdinalIgnoreCase) ? Color.FromRgb(0xC9, 0x7A, 0x0A) : Color.FromRgb(0x1F, 0x8A, 0x5B));
            _badgeText.Text = (_env.IsProd ? "● PRODUCTION  " : "● " + _env.Kind.ToUpperInvariant() + "  ") + _env.Name + "  ·  " + _env.Host;
        }

        private async System.Threading.Tasks.Task OnEnvChanged()
        {
            _env = _envBox.SelectedItem as EpmEnvironment;
            _client?.Dispose(); _client = null;
            _appBox.ItemsSource = null; _cubeBox.ItemsSource = null;
            _dims.Clear(); ShowEmptyHint(); _refresh.IsEnabled = false;
            UpdateBadge();
            if (_env == null) return;
            _settings.LastEnvId = _env.Id; SettingsStore.Save(_settings);

            var pwd = CredentialStore.ReadPassword(_env.CredentialTarget);
            if (pwd == null) { SetStatus("No saved password for this environment. Open the gear and save one.", "Warn"); return; }
            _client = new PlanningClient(_env, pwd);
            await Busy("Loading applications…", async ct =>
            {
                var apps = await _client.GetApplicationsAsync(ct);
                _loadingCombos = true;
                _appBox.ItemsSource = apps;
                _appBox.SelectedItem = apps.Contains(_env.DefaultApp) ? _env.DefaultApp : apps.FirstOrDefault();
                _loadingCombos = false;
                SetStatus(apps.Count + " application(s) on " + _env.Host + ".", "Ok");
            });
            if (_appBox.SelectedItem != null) await OnAppChanged();
        }

        private async System.Threading.Tasks.Task OnAppChanged()
        {
            var app = _appBox.SelectedItem as string;
            _cubeBox.ItemsSource = null; _dims.Clear(); ShowEmptyHint(); _refresh.IsEnabled = false;
            if (app == null || _client == null) return;
            await Busy("Loading cubes…", async ct =>
            {
                var cubes = await _client.GetCubesAsync(app, ct);
                _loadingCombos = true;
                _cubeBox.ItemsSource = cubes;
                _cubeBox.SelectedItem = cubes.Contains(_env.DefaultCube) ? _env.DefaultCube : cubes.FirstOrDefault();
                _loadingCombos = false;
                SetStatus(cubes.Count + " cube(s) in " + app + ".", "Ok");
            });
            if (_cubeBox.SelectedItem != null) await OnCubeChanged();
        }

        private async System.Threading.Tasks.Task OnCubeChanged()
        {
            var app = _appBox.SelectedItem as string; var cube = _cubeBox.SelectedItem as string;
            _dims.Clear(); _memberCache.Clear(); _refresh.IsEnabled = false;
            if (app == null || cube == null || _client == null) { ShowEmptyHint(); return; }
            await Busy("Loading dimensions…", async ct =>
            {
                var names = await _client.GetDimensionsAsync(app, cube, ct);
                var i = 0;
                foreach (var n in names)
                {
                    // sensible starting layout: first dim on rows, Period-like on columns, everything else in the POV
                    var axis = Axis.Pov;
                    if (i == 0 && names.Count > 2) axis = Axis.Rows;
                    if (n.Equals("Period", StringComparison.OrdinalIgnoreCase)) axis = Axis.Cols;
                    _dims.Add(new DimState { Name = n, Axis = axis });
                    i++;
                }
                if (!_dims.Any(d => d.Axis == Axis.Cols) && _dims.Count > 1) _dims[_dims.Count - 1].Axis = Axis.Cols;
                if (!_dims.Any(d => d.Axis == Axis.Rows) && _dims.Count > 0) _dims[0].Axis = Axis.Rows;
                RenderDims();
                _refresh.IsEnabled = true;
                SetStatus(names.Count + " dimension(s). Set each one to Rows, Columns or POV and add members.", "Ok");
            });
        }

        // ---------- dimension cards ----------

        private void ShowEmptyHint()
        {
            _dimPanel.Children.Clear();
            var t = new TextBlock { Text = "Choose an environment, application and cube to lay out your grid.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 16, 2, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            _dimPanel.Children.Add(t);
        }

        private void RenderDims()
        {
            _dimPanel.Children.Clear();
            foreach (var d in _dims) _dimPanel.Children.Add(BuildCard(d));
        }

        private UIElement BuildCard(DimState d)
        {
            var card = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 4) };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            var sp = new StackPanel(); card.Child = sp;

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            top.Children.Add(name);

            var seg = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2) };
            seg.SetResourceReference(Border.BackgroundProperty, "Surface2");
            var segRow = new StackPanel { Orientation = Orientation.Horizontal };
            var style = (Style)_res.MergedDictionaries[0]["Seg"];
            foreach (var a in new[] { Axis.Pov, Axis.Rows, Axis.Cols })
            {
                var rb = new RadioButton { Content = a == Axis.Pov ? "POV" : a == Axis.Rows ? "Rows" : "Cols", Style = style, GroupName = d.Name, IsChecked = d.Axis == a };
                var axis = a;
                rb.Checked += (s, e) =>
                {
                    if (d.Axis == axis) return;
                    d.Axis = axis;
                    if (axis == Axis.Pov && d.Members.Count > 1) d.Members = d.Members.Take(1).ToList();
                    RenderDims();
                };
                segRow.Children.Add(rb);
            }
            seg.Child = segRow;
            Grid.SetColumn(seg, 1); top.Children.Add(seg);
            sp.Children.Add(top);

            var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var m in d.Members.ToList()) chips.Children.Add(Chip(d, m));
            var add = new Button { Content = d.Axis == Axis.Pov && d.Members.Count > 0 ? "Change" : "+ Add members", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
            if (d.Axis == Axis.Pov) add.Content = d.Members.Count > 0 ? "Change" : "+ Pick member";
            add.Click += async (s, e) => await ShowPicker(d);
            chips.Children.Add(add);
            sp.Children.Add(chips);
            return card;
        }

        private UIElement Chip(DimState d, string text)
        {
            var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 3, 6, 3), Margin = new Thickness(0, 0, 6, 4) };
            b.SetResourceReference(Border.BackgroundProperty, "Accent");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = text, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            var x = new TextBlock { Text = "  ×", Foreground = Brushes.White, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold };
            x.MouseLeftButtonUp += (s, e) => { d.Members.Remove(text); RenderDims(); };
            row.Children.Add(x);
            b.Child = row;
            return b;
        }

        // ---------- member picker ----------

        private static readonly string[][] Expansions =
        {
            new[] { "Member only", "{0}" },
            new[] { "Children", "Children({0})" },
            new[] { "Children (incl. parent)", "IChildren({0})" },
            new[] { "Descendants", "Descendants({0})" },
            new[] { "Descendants (incl. parent)", "IDescendants({0})" },
            new[] { "Level 0 descendants", "ILvl0Descendants({0})" },
        };

        private async System.Threading.Tasks.Task ShowPicker(DimState d)
        {
            var app = _appBox.SelectedItem as string; var cube = _cubeBox.SelectedItem as string;
            if (app == null || cube == null || _client == null) return;

            var key = app + "|" + cube + "|" + d.Name;
            if (!_memberCache.TryGetValue(key, out var members))
            {
                members = null;
                await Busy("Loading " + d.Name + " members…", async ct =>
                {
                    members = await _client.GetMembersAsync(app, cube, d.Name, ct);
                    _memberCache[key] = members;
                    SetStatus(members.Count.ToString("N0") + " member(s) in " + d.Name + ".", "Ok");
                });
                if (members == null) return;
            }
            var single = d.Axis == Axis.Pov;

            var panel = new Grid { Margin = new Thickness(12) };
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = new TextBlock { Text = (single ? "Pick a member of " : "Add members to ") + d.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            panel.Children.Add(title);

            var search = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
            var mode = new ComboBox { Margin = new Thickness(0, 0, 0, 6), ItemsSource = Expansions.Select(x => x[0]).ToList(), SelectedIndex = 0, Visibility = single ? Visibility.Collapsed : Visibility.Visible };
            var top = new StackPanel(); top.Children.Add(search); top.Children.Add(mode);
            Grid.SetRow(top, 1); panel.Children.Add(top);

            var view = new ListCollectionView(members);
            var list = new ListBox { ItemsSource = view, SelectionMode = single ? SelectionMode.Single : SelectionMode.Extended };
            VirtualizingPanel.SetIsVirtualizing(list, true);
            search.TextChanged += (s, e) =>
            {
                var q = search.Text.Trim();
                view.Filter = q.Length == 0 ? (Predicate<object>)null : o =>
                {
                    var m = (MemberInfo)o;
                    return m.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (m.Alias != null && m.Alias.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                };
            };
            Grid.SetRow(list, 2); panel.Children.Add(list);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var cancel = new Button { Content = "Cancel", Margin = new Thickness(0, 0, 6, 0) };
            var ok = new Button { Content = single ? "Use member" : "Add", Style = (Style)_res.MergedDictionaries[0]["Primary"] };
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            Grid.SetRow(buttons, 3); panel.Children.Add(buttons);

            cancel.Click += (s, e) => HideOverlay();
            Action commit = () =>
            {
                var tpl = Expansions[Math.Max(mode.SelectedIndex, 0)][1];
                var picked = list.SelectedItems.Cast<MemberInfo>().Select(m => single ? m.Name : string.Format(tpl, m.Name)).ToList();
                if (picked.Count == 0) return;
                if (single) d.Members = picked.Take(1).ToList();
                else foreach (var p in picked) if (!d.Members.Contains(p)) d.Members.Add(p);
                HideOverlay(); RenderDims();
            };
            ok.Click += (s, e) => commit();
            list.MouseDoubleClick += (s, e) => { if (single) commit(); };

            _overlay.Children.Clear(); _overlay.Children.Add(panel); _overlay.Visibility = Visibility.Visible;
            search.Focus();
        }

        private void HideOverlay() { _overlay.Visibility = Visibility.Collapsed; _overlay.Children.Clear(); }

        // ---------- environment editor ----------

        private void ShowEnvEditor(EpmEnvironment env)
        {
            var isNew = env == null;
            var work = env ?? new EpmEnvironment { Name = "", Kind = "Dev" };
            var panel = new StackPanel { Margin = new Thickness(12) };
            var title = new TextBlock { Text = isNew ? "Add environment" : "Edit environment", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            panel.Children.Add(title);

            var name = new TextBox { Text = work.Name };
            var url = new TextBox { Text = work.BaseUrl };
            var kind = new ComboBox { ItemsSource = new[] { "Dev", "Test", "Prod" }, SelectedItem = work.Kind };
            var user = new TextBox { Text = work.Username };
            var pwd = new PasswordBox { Margin = new Thickness(0, 0, 0, 0) };
            panel.Children.Add(Labeled("Name", name)); panel.Children.Add(Spacer());
            panel.Children.Add(Labeled("Pod URL (https://host)", url)); panel.Children.Add(Spacer());
            panel.Children.Add(Labeled("Type", kind)); panel.Children.Add(Spacer());
            panel.Children.Add(Labeled("User name", user)); panel.Children.Add(Spacer());
            panel.Children.Add(Labeled(isNew ? "Password" : "Password (leave blank to keep the saved one)", pwd));
            var note = new TextBlock { Text = "Stored in Windows Credential Manager, never in a file.", FontSize = 11, Margin = new Thickness(2, 4, 0, 10) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            panel.Children.Add(note);

            var err = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
            err.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            panel.Children.Add(err);

            var row = new WrapPanel();
            var save = new Button { Content = "Save", Style = (Style)_res.MergedDictionaries[0]["Primary"], Margin = new Thickness(0, 0, 6, 6) };
            var import = new Button { Content = "Import from EPM Launchpad", Margin = new Thickness(0, 0, 6, 6) };
            var cancel = new Button { Content = "Close", Margin = new Thickness(0, 0, 6, 6) };
            row.Children.Add(save); row.Children.Add(import);
            if (!isNew)
            {
                var del = new Button { Content = "Delete", Margin = new Thickness(0, 0, 6, 6) };
                del.SetResourceReference(ForegroundProperty, "Danger");
                del.Click += (s, e) =>
                {
                    CredentialStore.Delete(work.CredentialTarget);
                    _settings.Environments.Remove(work); SettingsStore.Save(_settings);
                    HideOverlay(); LoadEnvironments();
                };
                row.Children.Add(del);
            }
            row.Children.Add(cancel);
            panel.Children.Add(row);

            cancel.Click += (s, e) => HideOverlay();
            import.Click += (s, e) =>
            {
                try
                {
                    var n = SettingsStore.ImportFromLaunchpad(_settings);
                    SettingsStore.Save(_settings);
                    err.Text = n == 0 ? "Nothing new to import (Launchpad not found or already imported)." : "";
                    if (n > 0) { HideOverlay(); LoadEnvironments(); SetStatus("Imported " + n + " environment(s) from EPM Launchpad.", "Ok"); }
                }
                catch (Exception ex) { err.Text = ex.Message; }
            };
            save.Click += (s, e) =>
            {
                var u = EpmEnvironment.NormalizeBaseUrl(url.Text);
                if (name.Text.Trim().Length == 0 || u.Length == 0 || user.Text.Trim().Length == 0) { err.Text = "Name, URL and user name are required."; return; }
                if (isNew && pwd.Password.Length == 0) { err.Text = "Enter a password."; return; }
                work.Name = name.Text.Trim(); work.BaseUrl = u; work.Username = user.Text.Trim(); work.Kind = (string)kind.SelectedItem ?? "Dev";
                try
                {
                    if (pwd.Password.Length > 0) CredentialStore.Save(work.CredentialTarget, work.Username, pwd.Password);
                }
                catch (Exception ex) { err.Text = ex.Message; return; }
                if (isNew) _settings.Environments.Add(work);
                _settings.LastEnvId = work.Id;
                SettingsStore.Save(_settings);
                HideOverlay(); LoadEnvironments();
            };

            _overlay.Children.Clear();
            _overlay.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            _overlay.Visibility = Visibility.Visible;
        }

        private static UIElement Spacer() => new Border { Height = 8 };

        // ---------- refresh ----------

        private async System.Threading.Tasks.Task OnRefresh()
        {
            var app = _appBox.SelectedItem as string; var cube = _cubeBox.SelectedItem as string;
            if (app == null || cube == null || _client == null) return;

            var pov = new AxisDef(); var rows = new AxisDef(); var cols = new AxisDef();
            foreach (var d in _dims)
            {
                var target = d.Axis == Axis.Pov ? pov : d.Axis == Axis.Rows ? rows : cols;
                if (d.Members.Count == 0)
                {
                    SetStatus("Add at least one member to " + d.Name + ".", "Warn");
                    return;
                }
                target.Dimensions.Add(d.Name);
                target.Members.Add(d.Members.ToList());
            }
            if (rows.Dimensions.Count == 0 || cols.Dimensions.Count == 0) { SetStatus("Put at least one dimension on Rows and one on Columns.", "Warn"); return; }

            _settings.SuppressMissing = _suppress.IsChecked == true;
            _settings.NewSheet = _newSheet.IsChecked == true;
            SettingsStore.Save(_settings);

            await Busy("Querying " + cube + "…", async ct =>
            {
                var slice = await _client.ExportDataSliceAsync(app, cube, pov, rows, cols, _settings.SuppressMissing, ct);
                if (slice.Data.Count == 0) { SetStatus("The query returned no data. Check the POV and members.", "Warn"); return; }
                SetStatus("Writing " + slice.Data.Count.ToString("N0") + " rows to Excel…");
                var where = SheetWriter.Write(slice, cube, _settings.NewSheet);
                SetStatus("Done: " + slice.Data.Count.ToString("N0") + " rows → " + where + " (" + DateTime.Now.ToString("t") + ")", "Ok");
            });
        }

        // ---------- theme & helpers ----------

        private void OnToggleTheme(object s, RoutedEventArgs e)
        {
            _settings.DarkTheme = !_settings.DarkTheme;
            Theme.Apply(_res, _settings.DarkTheme);
            _themeBtn.Content = _settings.DarkTheme ? "☀" : "☾";
            SettingsStore.Save(_settings);
        }

        /// <summary>Runs an async step with progress and Cancel, and shows any error in the status line instead of throwing into Excel.</summary>
        private async System.Threading.Tasks.Task Busy(string message, Func<CancellationToken, System.Threading.Tasks.Task> work)
        {
            _cts?.Cancel();
            var cts = new CancellationTokenSource(); _cts = cts;
            SetStatus(message);
            _progress.Visibility = Visibility.Visible; _cancel.Visibility = Visibility.Visible;
            var wasEnabled = _refresh.IsEnabled; _refresh.IsEnabled = false;
            try { await work(cts.Token); }
            catch (OperationCanceledException) { SetStatus("Cancelled."); }
            catch (PlanningException ex) { SetStatus(ex.Message, "Danger"); }
            catch (Exception ex) { SetStatus(ex.Message, "Danger"); }
            finally
            {
                if (_cts == cts)
                {
                    _progress.Visibility = Visibility.Collapsed; _cancel.Visibility = Visibility.Collapsed;
                    _refresh.IsEnabled = wasEnabled || _dims.Count > 0;
                }
            }
        }
    }
}
