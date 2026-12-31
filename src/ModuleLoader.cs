using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using PopDeck.Contracts;

namespace PopDeck
{
    /// <summary>
    /// Collectible AssemblyLoadContext for *.PopDeck.dll plugins that defers PopDeck.Contracts
    /// and all .NET/WPF/WinForms framework assemblies to AssemblyLoadContext.Default so single-file
    /// PublishSingleFile hosts share exact interface type identity with loaded modules.
    /// </summary>
    internal sealed class ModuleLoadContext : AssemblyLoadContext
    {
        private readonly string _moduleDir;

        public ModuleLoadContext(string moduleDllPath)
            : base(Path.GetFileNameWithoutExtension(moduleDllPath), isCollectible: true)
        {
            _moduleDir = Path.GetDirectoryName(moduleDllPath) ?? string.Empty;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            string? name = assemblyName.Name;
            if (string.IsNullOrWhiteSpace(name)) return null;

            // Always share PopDeck.Contracts and framework assemblies from Default ALC
            if (string.Equals(name, "PopDeck.Contracts", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Presentation", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "WindowsBase", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "mscorlib", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "netstandard", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string candidate = Path.Combine(_moduleDir, name + ".dll");
            if (File.Exists(candidate))
            {
                using var fs = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                return LoadFromStream(fs);
            }

            return null;
        }
    }

    public sealed class PopHostContextImpl : IPopHostContext
    {
        private readonly Func<string> _getDataDir;
        private readonly Func<bool> _getIsLight;
        private readonly Action<string, string?, Action?, int> _showToast;
        private readonly Action _toggleSideDrawer;
        private readonly Action _toggleSettings;

        public PopHostContextImpl(
            Func<string> getDataDir,
            Func<bool> getIsLight,
            Action<string, string?, Action?, int> showToast,
            Action toggleSideDrawer,
            Action toggleSettings)
        {
            _getDataDir = getDataDir;
            _getIsLight = getIsLight;
            _showToast = showToast;
            _toggleSideDrawer = toggleSideDrawer;
            _toggleSettings = toggleSettings;
        }

        public string ActiveDataDir => _getDataDir();
        public bool IsLightTheme => _getIsLight();

        public void ShowToast(string message, string? actionLabel = null, Action? actionCallback = null, int durationMs = 2300) =>
            _showToast(message, actionLabel, actionCallback, durationMs);

        public void RequestSideDrawerToggle() => _toggleSideDrawer();
        public void RequestSettingsToggle() => _toggleSettings();
    }

    public static class ModuleLoader
    {
        public const string ModuleSuffix = ".PopDeck.dll";
        /// <summary>Widgets from before the rename. The different ending keeps SnapDeck from loading PopDeck widgets in a shared folder.</summary>
        public const string SnapDeckSuffix = ".Module.dll";

        /// <summary>"C:\x\CalQuick.PopDeck.dll" and "CalQuick.Module.dll" -> "CalQuick".</summary>
        public static string ModuleStem(string dllPath)
        {
            string file = Path.GetFileName(dllPath);
            foreach (string suffix in new[] { ModuleSuffix, SnapDeckSuffix })
                if (file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return file.Substring(0, file.Length - suffix.Length);
            return Path.GetFileNameWithoutExtension(file);
        }

        /// <summary>All *.PopDeck.dll plugins in modulesDir, plus SnapDeck widgets that have no PopDeck version yet.</summary>
        public static List<string> DiscoverModuleDlls(string modulesDir)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(modulesDir) || !Directory.Exists(modulesDir))
                return result;

            try
            {
                result.AddRange(Directory.GetFiles(modulesDir, "*" + ModuleSuffix, SearchOption.TopDirectoryOnly));
                foreach (string file in Directory.GetFiles(modulesDir, "*" + SnapDeckSuffix, SearchOption.TopDirectoryOnly))
                {
                    if (!File.Exists(Path.Combine(modulesDir, ModuleStem(file) + ModuleSuffix))) result.Add(file);
                }
                result.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch { }

            return result;
        }

        /// <summary>
        /// Loads a single *.PopDeck.dll via a collectible ModuleLoadContext, verifies Authenticode
        /// and ContractApiVersion, and initializes it with fault isolation.
        /// </summary>
        public static LoadedModuleInstance LoadModule(
            string dllPath,
            bool requireSigned,
            Func<string, IPopHostContext> hostContextFactory,
            Func<string, string> resolveDataDir,
            Action<string, WidgetBadgeState>? onBadgeChanged = null)
        {
            string fallbackName = ModuleStem(dllPath);
            string fallbackId = fallbackName.ToLowerInvariant();
            if (dllPath.EndsWith(SnapDeckSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return new LoadedModuleInstance
                {
                    Id = fallbackId,
                    DisplayName = fallbackName,
                    Version = "0.0.0",
                    DllPath = dllPath,
                    LoadStatus = ModuleLoadStatus.MadeForSnapDeck,
                    ErrorMessage = $"This {fallbackName} was made for SnapDeck. Update it to use it in PopDeck. Its settings stay as they are."
                };
            }

            var sigStatus = ModuleUpdater.VerifyAuthenticode(dllPath);

            if (sigStatus == AuthenticodeStatus.InvalidSignature)
            {
                return new LoadedModuleInstance
                {
                    Id = fallbackId,
                    DisplayName = fallbackName,
                    DllPath = dllPath,
                    SignatureStatus = sigStatus,
                    LoadStatus = ModuleLoadStatus.Faulted,
                    ErrorMessage = "Blocked: invalid digital signature."
                };
            }

            if (requireSigned && sigStatus != AuthenticodeStatus.SignedValid)
            {
                return new LoadedModuleInstance
                {
                    Id = fallbackId,
                    DisplayName = fallbackName,
                    DllPath = dllPath,
                    SignatureStatus = sigStatus,
                    LoadStatus = ModuleLoadStatus.Faulted,
                    ErrorMessage = "Unsigned module blocked (Require Signed Modules is ON)."
                };
            }

            ModuleLoadContext? alc = null;
            try
            {
                alc = new ModuleLoadContext(dllPath);
                // Load via FileStream so the DLL on disk is never file-locked during in-place updates
                using var fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Assembly asm = alc.LoadFromStream(fs);

                Type? moduleType = null;
                foreach (var t in GetLoadableTypes(asm))
                {
                    if (!t.IsAbstract && !t.IsInterface && typeof(IPopWidgetModule).IsAssignableFrom(t))
                    {
                        moduleType = t;
                        break;
                    }
                }

                if (moduleType == null)
                {
                    alc.Unload();
                    return new LoadedModuleInstance
                    {
                        Id = fallbackId,
                        DisplayName = fallbackName,
                        DllPath = dllPath,
                        SignatureStatus = sigStatus,
                        LoadStatus = ModuleLoadStatus.Faulted,
                        ErrorMessage = "No IPopWidgetModule implementation found in DLL."
                    };
                }

                var mod = (IPopWidgetModule?)Activator.CreateInstance(moduleType);
                if (mod == null)
                {
                    alc.Unload();
                    return new LoadedModuleInstance
                    {
                        Id = fallbackId,
                        DisplayName = fallbackName,
                        DllPath = dllPath,
                        SignatureStatus = sigStatus,
                        LoadStatus = ModuleLoadStatus.Faulted,
                        ErrorMessage = "Failed to instantiate module."
                    };
                }

                if (mod.ContractApiVersion > PopContractVersion.Current)
                {
                    int reqVer = mod.ContractApiVersion;
                    string id = string.IsNullOrWhiteSpace(mod.Id) ? fallbackId : mod.Id.Trim().ToLowerInvariant();
                    string disp = string.IsNullOrWhiteSpace(mod.DisplayName) ? fallbackName : mod.DisplayName;
                    try { mod.Dispose(); } catch { }
                    alc.Unload();
                    return new LoadedModuleInstance
                    {
                        Id = id,
                        DisplayName = disp,
                        DllPath = dllPath,
                        SignatureStatus = sigStatus,
                        LoadStatus = ModuleLoadStatus.IncompatibleApi,
                        ErrorMessage = $"Requires PopDeck API v{reqVer} — update PopDeck to load."
                    };
                }

                string cleanId = string.IsNullOrWhiteSpace(mod.Id) ? fallbackId : mod.Id.Trim().ToLowerInvariant();
                string dataDir = resolveDataDir(cleanId);
                var hostCtx = hostContextFactory(cleanId);

                WidgetBadgeState? initialBadge = null;
                mod.BadgeChanged += badge =>
                {
                    if (badge != null) initialBadge = badge;
                    onBadgeChanged?.Invoke(cleanId, badge ?? new WidgetBadgeState());
                };

                mod.Initialize(hostCtx);

                var instance = new LoadedModuleInstance
                {
                    Id = cleanId,
                    DisplayName = string.IsNullOrWhiteSpace(mod.DisplayName) ? fallbackName : mod.DisplayName,
                    Version = string.IsNullOrWhiteSpace(mod.Version) ? "1.0.0" : mod.Version,
                    DefaultHotkey = mod.DefaultHotkey ?? string.Empty,
                    AccentColorHex = string.IsNullOrWhiteSpace(mod.AccentColorHex) ? "#60CDFF" : mod.AccentColorHex,
                    DllPath = dllPath,
                    ActiveDataDir = dataDir,
                    SignatureStatus = sigStatus,
                    LoadStatus = ModuleLoadStatus.Loaded,
                    Module = mod,
                    LoadContext = alc
                };

                instance.MainView = mod.CreateMainView();
                mod.ApplyTheme(hostCtx.IsLightTheme);
                if (initialBadge != null) instance.Badge = initialBadge;

                return instance;
            }
            catch (Exception ex)
            {
                try { alc?.Unload(); } catch { }
                return new LoadedModuleInstance
                {
                    Id = fallbackId,
                    DisplayName = fallbackName,
                    DllPath = dllPath,
                    SignatureStatus = sigStatus,
                    LoadStatus = ModuleLoadStatus.Faulted,
                    ErrorMessage = $"{ex.GetType().Name}: {ex.Message}"
                };
            }
        }

        private static IEnumerable<Type> GetLoadableTypes(Assembly asm)
        {
            try { return asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { return ex.Types.Where(t => t != null).Cast<Type>(); }
        }

        /// <summary>Checks whether a standalone sibling widget mutex is currently held.</summary>
        public static bool IsStandaloneRunning(string? mutexName)
        {
            if (string.IsNullOrWhiteSpace(mutexName)) return false;
            try
            {
                using var m = Mutex.OpenExisting(mutexName);
                return true;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Attempts to find the directory of a running standalone process so PopDeck can link its
        /// portable DataDir without copying or moving the standalone .exe.
        /// </summary>
        public static string? TryFindRunningProcessDirectory(string? processName)
        {
            if (string.IsNullOrWhiteSpace(processName)) return null;
            try
            {
                foreach (var proc in Process.GetProcessesByName(processName))
                {
                    try
                    {
                        string? path = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(path))
                            return Path.GetDirectoryName(path);
                    }
                    catch { }
                    finally { proc.Dispose(); }
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Signals a standalone sibling widget to shut down gracefully via its Exit event
        /// (if implemented) and disables its legacy Windows Run key so only PopDeck auto-starts.
        /// </summary>
        public static bool TryRequestStandaloneGracefulExit(string? exitEventName, string? runKeyName)
        {
            SettingsManager.DisableStandaloneStartupKey(runKeyName);
            if (string.IsNullOrWhiteSpace(exitEventName)) return false;
            try
            {
                using var ev = EventWaitHandle.OpenExisting(exitEventName);
                ev.Set();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
