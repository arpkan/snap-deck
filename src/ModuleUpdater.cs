using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PopDeck
{
    /// <summary>
    /// User-initiated module catalog fetcher, GitHub releases/latest resolver, SHA-256 checksum
    /// verifier, and Win32 WinVerifyTrust Authenticode signature inspector. Zero unsolicited
    /// background network calls at startup.
    /// </summary>
    public sealed class ModuleUpdater : IDisposable
    {
        private readonly HttpClient _http;
        private bool _disposed;

        public ModuleUpdater()
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("PopDeck/1.0 (Windows 11 Desktop Widget Suite)");
            _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        }

        public static string HostArchSlug =>
            RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";

        public static CatalogManifest CreateBuiltInCatalog() => new CatalogManifest
        {
            SchemaVersion = 1,
            Modules = new List<CatalogModuleItem>
            {
                new CatalogModuleItem
                {
                    Id = "audioroute",
                    DisplayName = "AudioRoute",
                    Description = "Audio routing & per-app volume",
                    Repo = "arpkan/audio-route",
                    AssetPattern = "AudioRoute.PopDeck.dll",
                    ArchAssetPattern = "AudioRoute.PopDeck-win-{arch}.dll",
                    ChecksumAsset = "SHA256SUMS.txt",
                    DefaultHotkey = "Ctrl+Alt+M",
                    AccentHex = "#60CDFF",
                    StandaloneMutex = @"Local\AudioRoute_Net8_SingleInstance_Mutex",
                    StandaloneExitEvent = @"Local\AudioRoute_Net8_Exit_Event",
                    StandaloneRunName = "AudioRoute",
                    SettingsFileName = "audioroute-settings.json"
                },
                new CatalogModuleItem
                {
                    Id = "camtune",
                    DisplayName = "CamTune",
                    Description = "Webcam lighting, presets & live preview",
                    Repo = "arpkan/cam-tune",
                    AssetPattern = "CamTune.PopDeck.dll",
                    ArchAssetPattern = "CamTune.PopDeck-win-{arch}.dll",
                    ChecksumAsset = "SHA256SUMS.txt",
                    DefaultHotkey = "Ctrl+Alt+N",
                    AccentHex = "#6EE7B7",
                    StandaloneMutex = @"Local\CamTune_Net8_SingleInstance_Mutex",
                    StandaloneExitEvent = @"Local\CamTune_Net8_Exit_Event",
                    StandaloneRunName = "CamTune",
                    SettingsFileName = "camtune-settings.json"
                },
                new CatalogModuleItem
                {
                    Id = "calquick",
                    DisplayName = "CalQuick",
                    Description = "Month glance, quick-add & holidays",
                    Repo = "arpkan/cal-quick",
                    AssetPattern = "CalQuick.PopDeck.dll",
                    ArchAssetPattern = "CalQuick.PopDeck-win-{arch}.dll",
                    ChecksumAsset = "SHA256SUMS.txt",
                    DefaultHotkey = "Ctrl+Alt+K",
                    AccentHex = "#A78BFA",
                    StandaloneMutex = @"Local\CalQuick_Net8_SingleInstance_Mutex",
                    StandaloneExitEvent = @"Local\CalQuick_Net8_Exit_Event",
                    StandaloneRunName = "CalQuick",
                    SettingsFileName = "calquick-settings.json"
                },
                new CatalogModuleItem
                {
                    Id = "timepulse",
                    DisplayName = "TimePulse",
                    Description = "3 world clocks with weather & visual timer",
                    Repo = "arpkan/time-pulse",
                    AssetPattern = "TimePulse.PopDeck.dll",
                    ArchAssetPattern = "TimePulse.PopDeck-win-{arch}.dll",
                    ChecksumAsset = "SHA256SUMS.txt",
                    DefaultHotkey = "Ctrl+Alt+T",
                    AccentHex = "#FB923C",
                    StandaloneMutex = @"Local\TimePulse_Net8_SingleInstance_Mutex",
                    StandaloneExitEvent = @"Local\TimePulse_Net8_Exit_Event",
                    StandaloneRunName = "TimePulse",
                    SettingsFileName = "timepulse-settings.json"
                },
                new CatalogModuleItem
                {
                    Id = "jotpad",
                    DisplayName = "JotPad",
                    Description = "Quick tasks for today and later, and a page for notes",
                    Repo = "arpkan/jot-pad",
                    AssetPattern = "JotPad.PopDeck.dll",
                    ArchAssetPattern = "JotPad.PopDeck-win-{arch}.dll",
                    ChecksumAsset = "SHA256SUMS.txt",
                    DefaultHotkey = "Ctrl+Alt+J",
                    AccentHex = "#FBBF24",
                    StandaloneMutex = @"Local\JotPad_Net8_SingleInstance_Mutex",
                    StandaloneExitEvent = @"Local\JotPad_Net8_Exit_Event",
                    StandaloneRunName = "JotPad",
                    SettingsFileName = "jotpad-settings.json"
                }
            }
        };

        public async Task<CatalogManifest> FetchCatalogManifestAsync(string catalogUrl, CancellationToken ct)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(catalogUrl) && catalogUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    using var resp = await _http.GetAsync(catalogUrl, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        var parsed = JsonSerializer.Deserialize<CatalogManifest>(json, SettingsManager.JsonOptions);
                        if (parsed != null && parsed.Modules.Count > 0)
                            return parsed;
                    }
                }
            }
            catch { }

            return CreateBuiltInCatalog();
        }

        public async Task<List<CatalogReleaseInfo>> QueryLatestReleasesAsync(CatalogManifest manifest, CancellationToken ct)
        {
            var tasks = new List<Task<CatalogReleaseInfo>>(manifest.Modules.Count);
            foreach (var item in manifest.Modules)
            {
                tasks.Add(QuerySingleReleaseAsync(item, ct));
            }
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return new List<CatalogReleaseInfo>(results);
        }

        private async Task<CatalogReleaseInfo> QuerySingleReleaseAsync(CatalogModuleItem item, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(item.Repo))
                return new CatalogReleaseInfo { Item = item, ErrorMessage = "No repository configured" };

            string url = $"https://api.github.com/repos/{item.Repo.Trim('/')}/releases/latest";
            try
            {
                using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return new CatalogReleaseInfo { Item = item, ErrorMessage = $"HTTP {(int)resp.StatusCode}" };

                string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                string tag = root.TryGetProperty("tag_name", out var tEl) ? (tEl.GetString() ?? string.Empty) : string.Empty;

                string primaryName = (item.AssetPattern ?? string.Empty).Replace("{arch}", HostArchSlug, StringComparison.OrdinalIgnoreCase);
                string archName = (item.ArchAssetPattern ?? string.Empty).Replace("{arch}", HostArchSlug, StringComparison.OrdinalIgnoreCase);
                string checksumName = string.IsNullOrWhiteSpace(item.ChecksumAsset) ? "SHA256SUMS.txt" : item.ChecksumAsset;

                string? dlUrl = null;
                string? matchedName = null;
                string? sumUrl = null;

                if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in assets.EnumerateArray())
                    {
                        string name = a.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty) : string.Empty;
                        string bUrl = a.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty) : string.Empty;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(bUrl)) continue;

                        if (string.Equals(name, checksumName, StringComparison.OrdinalIgnoreCase))
                        {
                            sumUrl = bUrl;
                        }
                        else if (!string.IsNullOrWhiteSpace(archName) && string.Equals(name, archName, StringComparison.OrdinalIgnoreCase))
                        {
                            dlUrl = bUrl;
                            matchedName = name;
                        }
                        else if (dlUrl == null && !string.IsNullOrWhiteSpace(primaryName) && string.Equals(name, primaryName, StringComparison.OrdinalIgnoreCase))
                        {
                            dlUrl = bUrl;
                            matchedName = name;
                        }
                    }
                }

                return new CatalogReleaseInfo
                {
                    Item = item,
                    LatestTag = tag,
                    DownloadUrl = dlUrl,
                    AssetName = matchedName,
                    ChecksumUrl = sumUrl,
                    ErrorMessage = dlUrl == null ? "No PopDeck version has been released yet" : null
                };
            }
            catch (Exception ex)
            {
                return new CatalogReleaseInfo { Item = item, ErrorMessage = ex.Message };
            }
        }

        public async Task<(bool Ok, string Message, string? InstalledDllPath, AuthenticodeStatus SignatureStatus)> DownloadAndInstallModuleAsync(
            CatalogReleaseInfo info,
            string modulesDir,
            bool requireSigned,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(info.DownloadUrl) || string.IsNullOrWhiteSpace(info.AssetName))
                return (false, "This release has no PopDeck version yet.", null, AuthenticodeStatus.Unsigned);

            if (string.IsNullOrWhiteSpace(info.ChecksumUrl))
                return (false, "Release is missing SHA256SUMS.txt checksum manifest.", null, AuthenticodeStatus.Unsigned);

            string? tempFile = null;
            try
            {
                string sumsText = await _http.GetStringAsync(info.ChecksumUrl, ct).ConfigureAwait(false);
                var expectedMap = ParseSha256Sums(sumsText);
                if (!expectedMap.TryGetValue(info.AssetName, out string? expectedHex) || string.IsNullOrWhiteSpace(expectedHex))
                    return (false, $"SHA256SUMS.txt does not list {info.AssetName}.", null, AuthenticodeStatus.Unsigned);

                byte[] bytes = await _http.GetByteArrayAsync(info.DownloadUrl, ct).ConfigureAwait(false);
                string actualHex = ComputeSha256Hex(bytes);
                if (!string.Equals(actualHex, expectedHex, StringComparison.OrdinalIgnoreCase))
                    return (false, "SHA-256 checksum mismatch — download aborted.", null, AuthenticodeStatus.InvalidSignature);

                Directory.CreateDirectory(modulesDir);
                tempFile = Path.Combine(modulesDir, $".dl-{Guid.NewGuid():N}.tmp");
                await File.WriteAllBytesAsync(tempFile, bytes, ct).ConfigureAwait(false);

                var sigStatus = VerifyAuthenticode(tempFile);
                if (sigStatus == AuthenticodeStatus.InvalidSignature)
                    return (false, "Invalid Authenticode signature — install aborted.", null, sigStatus);

                if (requireSigned && sigStatus != AuthenticodeStatus.SignedValid)
                    return (false, "Unsigned module blocked (Require Signed Modules is ON).", null, sigStatus);

                string targetName = NormalizeModuleFileName(info.Item.DisplayName);
                string finalPath = Path.Combine(modulesDir, targetName);
                File.Move(tempFile, finalPath, overwrite: true);
                tempFile = null;

                string badge = sigStatus == AuthenticodeStatus.SignedValid ? "Signed + SHA-256 OK" : "SHA-256 OK (Unsigned)";
                return (true, $"Installed {info.Item.DisplayName} {info.LatestTag} ({badge})", finalPath, sigStatus);
            }
            catch (Exception ex)
            {
                return (false, $"Install failed: {ex.Message}", null, AuthenticodeStatus.Unsigned);
            }
            finally
            {
                if (!string.IsNullOrEmpty(tempFile))
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                }
            }
        }

        public static (bool Ok, string Message, string? InstalledDllPath, AuthenticodeStatus SignatureStatus) ImportLocalModuleDll(
            string sourcePath,
            string modulesDir,
            bool requireSigned)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return (false, "Selected file does not exist.", null, AuthenticodeStatus.Unsigned);

            string fileName = Path.GetFileName(sourcePath);
            if (fileName.EndsWith(ModuleLoader.SnapDeckSuffix, StringComparison.OrdinalIgnoreCase))
                return (false, $"This file was made for SnapDeck. Use {ModuleLoader.ModuleStem(fileName)}{ModuleLoader.ModuleSuffix} instead.", null, AuthenticodeStatus.Unsigned);
            if (!fileName.EndsWith(ModuleLoader.ModuleSuffix, StringComparison.OrdinalIgnoreCase))
                return (false, "Only native *.PopDeck.dll plugins can be imported into PopDeck.", null, AuthenticodeStatus.Unsigned);

            var sig = VerifyAuthenticode(sourcePath);
            if (sig == AuthenticodeStatus.InvalidSignature)
                return (false, "Blocked: selected DLL has an invalid digital signature.", null, sig);

            if (requireSigned && sig != AuthenticodeStatus.SignedValid)
                return (false, "Unsigned module blocked (Require Signed Modules is ON).", null, sig);

            try
            {
                Directory.CreateDirectory(modulesDir);
                string destPath = Path.Combine(modulesDir, fileName);
                if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                {
                    string tmp = destPath + "." + Environment.ProcessId + ".tmp";
                    File.Copy(sourcePath, tmp, overwrite: true);
                    File.Move(tmp, destPath, overwrite: true);
                }
                return (true, $"Imported {fileName}", destPath, sig);
            }
            catch (Exception ex)
            {
                return (false, $"Import failed: {ex.Message}", null, sig);
            }
        }

        public static string NormalizeModuleFileName(string displayName)
        {
            string clean = (displayName ?? "Widget").Trim().Replace(" ", "");
            if (clean.EndsWith(".PopDeck.dll", StringComparison.OrdinalIgnoreCase)) return clean;
            return $"{clean}.PopDeck.dll";
        }

        public static Dictionary<string, string> ParseSha256Sums(string content)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(content)) return map;

            using var sr = new StringReader(content);
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
                int split = trimmed.IndexOfAny(new[] { ' ', '\t' });
                if (split <= 0) continue;
                string hash = trimmed.Substring(0, split).Trim();
                string file = trimmed.Substring(split).Trim().TrimStart('*');
                if (hash.Length == 64 && !string.IsNullOrWhiteSpace(file))
                {
                    map[Path.GetFileName(file)] = hash.ToLowerInvariant();
                }
            }
            return map;
        }

        public static string ComputeSha256Hex(byte[] bytes)
        {
            byte[] hash = SHA256.HashData(bytes);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        public static int CompareVersions(string? a, string? b)
        {
            static Version ParseOrZero(string? raw)
            {
                string s = (raw ?? "0.0.0").Trim().TrimStart('v', 'V');
                int dash = s.IndexOf('-');
                if (dash >= 0) s = s.Substring(0, dash);
                return Version.TryParse(s, out var v) ? v : new Version(0, 0, 0);
            }
            return ParseOrZero(a).CompareTo(ParseOrZero(b));
        }

        #region Win32 WinVerifyTrust Authenticode Verification

        private static readonly Guid WintrustActionGenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        private const uint WtdUiNone = 2;
        private const uint WtdRevokeNone = 0;
        private const uint WtdChoiceFile = 1;
        private const uint WtdStateActionVerify = 1;
        private const uint WtdStateActionClose = 2;
        private const uint TrustENoSignature = 0x800B0100;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);

        public static AuthenticodeStatus VerifyAuthenticode(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return AuthenticodeStatus.Unsigned;

            IntPtr fileInfoPtr = IntPtr.Zero;
            var wtd = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeNone,
                dwUnionChoice = WtdChoiceFile,
                dwStateAction = WtdStateActionVerify
            };

            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = Path.GetFullPath(filePath)
                };
                fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
                wtd.pFile = fileInfoPtr;

                uint status = WinVerifyTrust(IntPtr.Zero, WintrustActionGenericVerifyV2, ref wtd);

                wtd.dwStateAction = WtdStateActionClose;
                WinVerifyTrust(IntPtr.Zero, WintrustActionGenericVerifyV2, ref wtd);

                if (status == 0) return AuthenticodeStatus.SignedValid;
                if (status == TrustENoSignature) return AuthenticodeStatus.Unsigned;
                return AuthenticodeStatus.InvalidSignature;
            }
            catch
            {
                return AuthenticodeStatus.Unsigned;
            }
            finally
            {
                if (fileInfoPtr != IntPtr.Zero)
                {
                    Marshal.DestroyStructure<WINTRUST_FILE_INFO>(fileInfoPtr);
                    Marshal.FreeHGlobal(fileInfoPtr);
                }
            }
        }

        #endregion

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _http.Dispose();
        }
    }
}
