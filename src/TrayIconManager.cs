using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace SnapDeck
{
    public sealed class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _iconNormal;
        private readonly Icon _iconUpdate;
        private readonly ContextMenuStrip _menu;
        private readonly Font _boldFont;
        private bool _showingAlert;
        private bool _disposed;

        public event Action? ToggleShowRequested;
        public event Action? OpenAllDockedRequested;
        public event Action<string>? FocusModuleRequested;
        public event Action? DockAllPopoutsRequested;
        public event Action? CheckUpdatesRequested;
        public event Action? ToggleTopmostRequested;
        public event Action? ToggleStartupRequested;
        public event Action? ResetLayoutRequested;
        public event Action? ExitRequested;

        public Func<IReadOnlyList<LoadedModuleInstance>>? GetLoadedModules;
        public Func<bool>? GetTopmostState;
        public Func<bool>? GetStartupState;

        public TrayIconManager()
        {
            _iconNormal = LoadEmbeddedIcon("SnapDeck.assets.snapdeck.ico");
            _iconUpdate = LoadEmbeddedIcon("SnapDeck.assets.snapdeck-update.ico");
            _menu = new ContextMenuStrip();
            _boldFont = new Font(_menu.Font, FontStyle.Bold);
            _menu.Opening += (_, _) => RebuildMenu();

            _notifyIcon = new NotifyIcon
            {
                Icon = _iconNormal,
                Text = "SnapDeck",
                ContextMenuStrip = _menu,
                Visible = true
            };

            _notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                    ToggleShowRequested?.Invoke();
            };
        }

        public void UpdateStatus(bool hasAlertOrUpdate, string tooltip)
        {
            if (_disposed) return;
            if (_showingAlert != hasAlertOrUpdate)
            {
                _showingAlert = hasAlertOrUpdate;
                _notifyIcon.Icon = hasAlertOrUpdate ? _iconUpdate : _iconNormal;
            }
            string clean = string.IsNullOrWhiteSpace(tooltip) ? "SnapDeck" : tooltip;
            _notifyIcon.Text = clean.Length <= 63 ? clean : clean.Substring(0, 62) + "…";
        }

        private void RebuildMenu()
        {
            var oldItems = new List<ToolStripItem>(_menu.Items.Count);
            foreach (ToolStripItem item in _menu.Items) oldItems.Add(item);
            _menu.Items.Clear();
            foreach (var old in oldItems) old.Dispose();

            var showItem = new ToolStripMenuItem("Show / Hide SnapDeck (Ctrl+Alt+D)") { Font = _boldFont };
            showItem.Click += (_, _) => ToggleShowRequested?.Invoke();
            _menu.Items.Add(showItem);

            var allItem = new ToolStripMenuItem("Open All Docked");
            allItem.Click += (_, _) => OpenAllDockedRequested?.Invoke();
            _menu.Items.Add(allItem);

            var modules = GetLoadedModules?.Invoke();
            bool anyPoppedOut = false;
            if (modules != null && modules.Count > 0)
            {
                _menu.Items.Add(new ToolStripSeparator());
                foreach (var m in modules)
                {
                    if (m.IsPoppedOut) anyPoppedOut = true;
                    string suffix = m.IsPoppedOut ? " (Popped Out)" : (string.IsNullOrWhiteSpace(m.DefaultHotkey) ? "" : $" ({m.DefaultHotkey})");
                    var modItem = new ToolStripMenuItem($"{m.DisplayName}{suffix}");
                    string id = m.Id;
                    modItem.Click += (_, _) => FocusModuleRequested?.Invoke(id);
                    _menu.Items.Add(modItem);
                }
            }

            if (anyPoppedOut)
            {
                var dockAllItem = new ToolStripMenuItem("Dock All Popped-Out Windows");
                dockAllItem.Click += (_, _) => DockAllPopoutsRequested?.Invoke();
                _menu.Items.Add(dockAllItem);
            }

            _menu.Items.Add(new ToolStripSeparator());

            var updateItem = new ToolStripMenuItem("Check for Module Updates…");
            updateItem.Click += (_, _) => CheckUpdatesRequested?.Invoke();
            _menu.Items.Add(updateItem);

            var topItem = new ToolStripMenuItem("Always on Top") { Checked = GetTopmostState?.Invoke() == true };
            topItem.Click += (_, _) => ToggleTopmostRequested?.Invoke();
            _menu.Items.Add(topItem);

            var startItem = new ToolStripMenuItem("Start with Windows") { Checked = GetStartupState?.Invoke() == true };
            startItem.Click += (_, _) => ToggleStartupRequested?.Invoke();
            _menu.Items.Add(startItem);

            var resetItem = new ToolStripMenuItem("Reset Layout & Position");
            resetItem.Click += (_, _) => ResetLayoutRequested?.Invoke();
            _menu.Items.Add(resetItem);

            _menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("Exit SnapDeck");
            exitItem.Click += (_, _) => ExitRequested?.Invoke();
            _menu.Items.Add(exitItem);
        }

        private static Icon LoadEmbeddedIcon(string resourceName)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream != null)
                    return new Icon(stream, SystemInformation.SmallIconSize);
            }
            catch { }
            return (Icon)SystemIcons.Application.Clone();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _boldFont.Dispose();
            _iconNormal.Dispose();
            _iconUpdate.Dispose();
        }
    }
}
