using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.RegularExpressions;

namespace OsuSplitter
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            PrintBanner();

            var options = ParseArguments(args);
            if (options.ShowHelp)
            {
                PrintHelp();
                return;
            }

            try
            {
                RunSplitter(options);
            }
            catch (Exception ex)
            {
                PrintError($"Error: {ex.Message}");
                if (options.Verbose)
                {
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.WriteLine(ex.ToString());
                    Console.ResetColor();
                }
                Environment.Exit(1);
            }
        }

        private static void PrintBanner()
        {
            Console.ForegroundColor = ConsoleColor.Magenta;
            Console.WriteLine("╔════════════════════════════════════════════════════════════╗");
            Console.WriteLine("║            osu-splitter (osu!lazer CLI edition)            ║");
            Console.WriteLine("╚════════════════════════════════════════════════════════════╝");
            Console.ResetColor();
        }

        private static void PrintHelp()
        {
            Console.WriteLine("Usage:");
            Console.WriteLine("  osu-splitter -<number-of-parts>       e.g. osu-splitter -3");
            Console.WriteLine("  osu-splitter <number-of-parts>        e.g. osu-splitter 3");
            Console.WriteLine("  osu-splitter --parts <number>         e.g. osu-splitter --parts 4");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  -n, -p, --parts <N>   Number of parts to split beatmap into (default: 2)");
            Console.WriteLine("  -new, --new           Create a separate new mapset (default: true)");
            Console.WriteLine("  --merge               Merge practice diffs into the existing actual mapset");
            Console.WriteLine("  --suffix <text>       Mapset suffix name when creating new mapset (default: -new)");
            Console.WriteLine("  --filter <text>       Select beatmap matching text instead of auto-detecting");
            Console.WriteLine("  --no-import           Package .osz but do not trigger automatic lazer import");
            Console.WriteLine("  --out <path>          Save output .osz to specific file/directory");
            Console.WriteLine("  --storage <path>      Override osu!lazer storage directory");
            Console.WriteLine("  --bin <path>          Override osu!lazer binary directory");
            Console.WriteLine("  -v, --verbose         Show verbose debug details");
            Console.WriteLine("  -h, --help            Show this help message");
            Console.WriteLine();
            Console.WriteLine("Examples:");
            Console.WriteLine("  osu-splitter -3       Split currently playing beatmap into 3 parts (as new mapset)");
            Console.WriteLine("  osu-splitter -new -4  Explicitly split into 4 parts with -new mapset");
            Console.WriteLine("  osu-splitter --merge -2 Merge 2 split parts into the original mapset");
        }

        private class CliOptions
        {
            public int Parts { get; set; } = 2;
            public bool NewMapset { get; set; } = true;
            public string SetSuffix { get; set; } = "-new";
            public string? Filter { get; set; }
            public bool NoImport { get; set; }
            public string? OutputPath { get; set; }
            public string? StorageDirOverride { get; set; }
            public string? BinDirOverride { get; set; }
            public bool Verbose { get; set; }
            public bool ShowHelp { get; set; }
        }

        private static CliOptions ParseArguments(string[] args)
        {
            var options = new CliOptions();

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i].Trim();

                if (arg is "-h" or "--help" or "help")
                {
                    options.ShowHelp = true;
                    return options;
                }

                if (arg is "-v" or "--verbose")
                {
                    options.Verbose = true;
                    continue;
                }

                if (arg == "--no-import")
                {
                    options.NoImport = true;
                    continue;
                }

                if (arg is "-n" or "-p" or "--parts" && i + 1 < args.Length)
                {
                    if (int.TryParse(args[++i], out int n))
                        options.Parts = n;
                    continue;
                }

                if (arg == "--filter" && i + 1 < args.Length)
                {
                    options.Filter = args[++i];
                    continue;
                }

                if (arg == "--out" && i + 1 < args.Length)
                {
                    options.OutputPath = args[++i];
                    continue;
                }

                if (arg == "--storage" && i + 1 < args.Length)
                {
                    options.StorageDirOverride = args[++i];
                    continue;
                }

                if (arg is "-new" or "--new")
                {
                    options.NewMapset = true;
                    continue;
                }

                if (arg == "--merge")
                {
                    options.NewMapset = false;
                    continue;
                }

                if (arg == "--suffix" && i + 1 < args.Length)
                {
                    options.SetSuffix = args[++i];
                    continue;
                }

                if (arg == "--bin" && i + 1 < args.Length)
                {
                    options.BinDirOverride = args[++i];
                    continue;
                }

                // Check shorthand notation: -3 or -4 or 3 or 4
                if (arg.StartsWith('-') && int.TryParse(arg.Substring(1), out int dashNum))
                {
                    options.Parts = dashNum;
                    continue;
                }

                if (int.TryParse(arg, out int plainNum))
                {
                    options.Parts = plainNum;
                    continue;
                }
            }

            if (options.Parts < 2)
            {
                throw new ArgumentException("Number of parts must be at least 2.");
            }

            return options;
        }

        private static void RunSplitter(CliOptions options)
        {
            // 1. Locate running osu! process
            var (osuProc, procExePath) = FindOsuProcess();
            if (osuProc != null)
            {
                PrintSuccess($"Detected running osu!lazer process (PID: {osuProc.Id})");
            }
            else
            {
                PrintWarning("osu!lazer process is not currently running. Attempting offline detection...");
            }

            // 2. Locate osu!lazer binary directory (for assemblies)
            string lazerBinDir = options.BinDirOverride
                ?? FindLazerBinDir(osuProc, procExePath)
                ?? throw new DirectoryNotFoundException("Could not locate osu!lazer installation binaries (osu.Game.dll). Use --bin <path> to specify.");

            if (options.Verbose)
                PrintInfo($"Lazer binaries directory: {lazerBinDir}");

            // 3. Locate osu!lazer storage directory
            string storageDir = options.StorageDirOverride
                ?? FindLazerStorageDir(osuProc)
                ?? throw new DirectoryNotFoundException("Could not locate osu!lazer storage directory (storage.ini or client.realm). Use --storage <path> to specify.");

            PrintSuccess($"Storage directory: {storageDir}");

            // 4. Detect what is currently playing / selected from logs
            string? detectedBeatmapLogString = null;
            if (string.IsNullOrEmpty(options.Filter))
            {
                detectedBeatmapLogString = ReadCurrentBeatmapFromLogs(storageDir);
                if (!string.IsNullOrEmpty(detectedBeatmapLogString))
                {
                    PrintInfo($"Active beatmap in log: {detectedBeatmapLogString}");
                }
            }

            // 5. Connect to client.realm using osu!lazer assemblies
            SetupAssemblyResolution(lazerBinDir);

            PrintInfo("Querying osu!lazer database (client.realm)...");
            var (beatmapInfo, beatmapSet, osuRelativeHashPath) = QueryBeatmap(storageDir, lazerBinDir, detectedBeatmapLogString, options.Filter);

            string title = beatmapInfo.Metadata?.Title ?? "Unknown Title";
            string artist = beatmapInfo.Metadata?.Artist ?? "Unknown Artist";
            string diffName = beatmapInfo.DifficultyName ?? "Unknown Difficulty";
            string targetFilename = beatmapInfo.File?.Filename ?? $"{title} [{diffName}].osu";

            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"  Title:      {artist} - {title}");
            Console.WriteLine($"  Difficulty: {diffName}");
            Console.WriteLine($"  Beatmap:    {targetFilename}");
            Console.ResetColor();
            Console.WriteLine();

            // 6. Read and split the beatmap
            string osuFileFullPath = Path.Combine(storageDir, "files", osuRelativeHashPath);
            if (!File.Exists(osuFileFullPath))
            {
                throw new FileNotFoundException($"Beatmap .osu file not found in storage: {osuFileFullPath}");
            }

            if (options.NewMapset)
            {
                PrintInfo($"Mode: Creating separate practice mapset with suffix '{options.SetSuffix}'");
            }
            else
            {
                PrintInfo("Mode: Merging practice diffs into existing actual mapset");
            }

            var (splitPartFiles, hitObjectsCount, objectsPerPart) = SplitBeatmap(
                osuFileFullPath, targetFilename, diffName, options.Parts, options.NewMapset, options.SetSuffix);

            PrintSuccess($"Total hit objects: {hitObjectsCount}");
            PrintSuccess($"Splitting into {options.Parts} parts:");
            for (int i = 0; i < objectsPerPart.Count; i++)
            {
                Console.WriteLine($"    • Part {i + 1}/{options.Parts}: {objectsPerPart[i]} hit objects");
            }

            // 7. Package into .osz archive
            string oszOutputPath = PackageOsz(
                storageDir, beatmapSet, targetFilename, splitPartFiles, options.OutputPath, options.NewMapset, options.SetSuffix);
            PrintSuccess($"Created beatmap package: {oszOutputPath}");

            // 8. Auto-import into osu!lazer
            if (!options.NoImport)
            {
                PrintInfo("Sending beatmap package to osu!lazer for import...");
                bool imported = TriggerLazerImport(oszOutputPath, procExePath);
                if (imported)
                {
                    PrintSuccess("Beatmap successfully imported into osu!lazer!");
                    if (string.IsNullOrEmpty(options.OutputPath) && File.Exists(oszOutputPath))
                    {
                        try { File.Delete(oszOutputPath); } catch { }
                    }
                }
                else
                {
                    PrintWarning($"Could not automatically import into osu!lazer. Package saved at:\n{oszOutputPath}");
                }
            }
            else
            {
                PrintInfo($"Beatmap package ready at:\n{oszOutputPath}");
            }

            Console.WriteLine();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("✨ Done! Enjoy practicing!");
            Console.ResetColor();
        }

        private static (Process? proc, string? exePath) FindOsuProcess()
        {
            string[] names = { "osu!", "osu-lazer", "osu" };
            foreach (var name in names)
            {
                var procs = Process.GetProcessesByName(name);
                if (procs.Length > 0)
                {
                    var proc = procs[0];
                    string? exePath = null;
                    try
                    {
                        exePath = proc.MainModule?.FileName;
                    }
                    catch
                    {
                        // On Linux, try /proc/<pid>/exe
                        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                        {
                            string procExe = $"/proc/{proc.Id}/exe";
                            if (File.Exists(procExe))
                            {
                                try
                                {
                                    exePath = File.ResolveLinkTarget(procExe, true)?.FullName;
                                }
                                catch { }
                            }
                        }
                    }
                    return (proc, exePath);
                }
            }
            return (null, null);
        }

        private static string? FindLazerBinDir(Process? osuProc, string? procExePath)
        {
            if (!string.IsNullOrEmpty(procExePath))
            {
                string dir = Path.GetDirectoryName(procExePath)!;
                if (File.Exists(Path.Combine(dir, "osu.Game.dll")))
                    return dir;
            }

            // Search in Linux PATH
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                string[] candidates = {
                    "/run/current-system/sw/bin/osu!",
                    "/home/afterlight/.local/bin/osu-lazer",
                    "/usr/bin/osu-lazer",
                    "/usr/bin/osu!"
                };

                foreach (var c in candidates)
                {
                    if (File.Exists(c))
                    {
                        try
                        {
                            string resolved = File.ResolveLinkTarget(c, true)?.FullName ?? c;
                            string dir = Path.GetDirectoryName(resolved)!;
                            if (File.Exists(Path.Combine(dir, "osu.Game.dll")))
                                return dir;
                        }
                        catch { }
                    }
                }

                // Check nix store
                try
                {
                    var nixDirs = Directory.GetDirectories("/nix/store", "*osu-lazer*");
                    foreach (var nd in nixDirs)
                    {
                        string binDir = Path.Combine(nd, "usr", "bin");
                        if (File.Exists(Path.Combine(binDir, "osu.Game.dll")))
                            return binDir;
                    }
                }
                catch { }
            }

            // Windows paths
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string[] winCandidates = {
                    Path.Combine(localApp, "osulazer"),
                    Path.Combine(localApp, "osu!"),
                    Path.Combine(localApp, "osu")
                };
                foreach (var wc in winCandidates)
                {
                    if (Directory.Exists(wc) && File.Exists(Path.Combine(wc, "osu.Game.dll")))
                        return wc;
                }
            }

            return null;
        }

        private static string? FindLazerStorageDir(Process? osuProc)
        {
            // First check running process open files if on Linux
            if (osuProc != null && RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                try
                {
                    string fdDir = $"/proc/{osuProc.Id}/fd";
                    if (Directory.Exists(fdDir))
                    {
                        foreach (var fd in Directory.GetFiles(fdDir))
                        {
                            try
                            {
                                string target = File.ResolveLinkTarget(fd, true)?.FullName ?? "";
                                if (target.EndsWith("client.realm"))
                                {
                                    return Path.GetDirectoryName(target);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // Standard locations
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string baseConfigDir = "";

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                baseConfigDir = Path.Combine(home, ".local", "share", "osu");
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                baseConfigDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "osu");
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                baseConfigDir = Path.Combine(home, "Library", "Application Support", "osu");
            }

            if (Directory.Exists(baseConfigDir))
            {
                string storageIni = Path.Combine(baseConfigDir, "storage.ini");
                if (File.Exists(storageIni))
                {
                    foreach (var line in File.ReadAllLines(storageIni))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("FullPath", StringComparison.OrdinalIgnoreCase))
                        {
                            var parts = trimmed.Split('=', 2);
                            if (parts.Length == 2)
                            {
                                string customPath = parts[1].Trim();
                                if (Directory.Exists(customPath))
                                    return customPath;
                            }
                        }
                    }
                }

                if (File.Exists(Path.Combine(baseConfigDir, "client.realm")))
                    return baseConfigDir;
            }

            return null;
        }

        private static string? ReadCurrentBeatmapFromLogs(string storageDir)
        {
            string logsDir = Path.Combine(storageDir, "logs");
            if (!Directory.Exists(logsDir))
                return null;

            var runtimeLogs = Directory.GetFiles(logsDir, "*.runtime.log")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();

            if (runtimeLogs.Count == 0)
                return null;

            string latestLog = runtimeLogs[0];
            try
            {
                using var fs = new FileStream(latestLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(fs);

                var recentLines = new List<string>();
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    recentLines.Add(line);
                    if (recentLines.Count > 1000)
                        recentLines.RemoveAt(0);
                }

                // Look for: Game-wide working beatmap updated to <Artist> - <Title> (<Creator>) [<Difficulty>]
                for (int i = recentLines.Count - 1; i >= 0; i--)
                {
                    string l = recentLines[i];
                    int idx = l.IndexOf("Game-wide working beatmap updated to ", StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        return l.Substring(idx + "Game-wide working beatmap updated to ".Length).Trim();
                    }
                }
            }
            catch { }

            return null;
        }

        private static void SetupAssemblyResolution(string lazerBinDir)
        {
            AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
            {
                string candidate = Path.Combine(lazerBinDir, assemblyName.Name + ".dll");
                if (File.Exists(candidate))
                    return context.LoadFromAssemblyPath(candidate);
                return null;
            };

            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (assembly, unmanagedDllName) =>
            {
                string candidate = Path.Combine(lazerBinDir, unmanagedDllName);
                if (File.Exists(candidate)) return NativeLibrary.Load(candidate);
                if (!unmanagedDllName.EndsWith(".so") && !unmanagedDllName.EndsWith(".dll") && !unmanagedDllName.EndsWith(".dylib"))
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    {
                        candidate = Path.Combine(lazerBinDir, unmanagedDllName + ".so");
                        if (File.Exists(candidate)) return NativeLibrary.Load(candidate);
                    }
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        candidate = Path.Combine(lazerBinDir, unmanagedDllName + ".dll");
                        if (File.Exists(candidate)) return NativeLibrary.Load(candidate);
                    }
                }
                return IntPtr.Zero;
            };
        }

        private static (dynamic beatmapInfo, dynamic beatmapSet, string relativeHashPath) QueryBeatmap(
            string storageDir, string lazerBinDir, string? logMatchString, string? filterString)
        {
            var fwAsm = Assembly.LoadFrom(Path.Combine(lazerBinDir, "osu.Framework.dll"));
            var gameAsm = Assembly.LoadFrom(Path.Combine(lazerBinDir, "osu.Game.dll"));

            var storageType = fwAsm.GetType("osu.Framework.Platform.NativeStorage")
                ?? throw new InvalidOperationException("Could not find NativeStorage type.");
            var storage = Activator.CreateInstance(storageType, new object?[] { storageDir, null });

            var realmAccessType = gameAsm.GetType("osu.Game.Database.RealmAccess")
                ?? throw new InvalidOperationException("Could not find RealmAccess type.");
            var realmAccess = Activator.CreateInstance(realmAccessType, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance,
                null, new object?[] { storage, "client.realm", null }, null);

            var getRealmInstanceMethod = realmAccessType.GetMethod("getRealmInstance", BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException("Could not find getRealmInstance method.");
            var realm = getRealmInstanceMethod.Invoke(realmAccess, null);

            var beatmapInfoType = gameAsm.GetType("osu.Game.Beatmaps.BeatmapInfo")
                ?? throw new InvalidOperationException("Could not find BeatmapInfo type.");
            var allMethod = realm?.GetType().GetMethod("All", Type.EmptyTypes)?.MakeGenericMethod(beatmapInfoType)
                ?? throw new InvalidOperationException("Could not find Realm.All method.");

            dynamic beatmapsQuery = allMethod.Invoke(realm, null)!;
            var allBeatmaps = ((System.Collections.IEnumerable)beatmapsQuery).Cast<dynamic>();

            dynamic? selectedBeatmap = null;

            // 1. If custom filter specified
            if (!string.IsNullOrEmpty(filterString))
            {
                selectedBeatmap = allBeatmaps.FirstOrDefault(b =>
                    b.ToString().Contains(filterString, StringComparison.OrdinalIgnoreCase)
                    || ((string)b.DifficultyName).Contains(filterString, StringComparison.OrdinalIgnoreCase)
                    || ((string)(b.Metadata?.Title ?? "")).Contains(filterString, StringComparison.OrdinalIgnoreCase));
            }

            // 2. If log string found
            if (selectedBeatmap == null && !string.IsNullOrEmpty(logMatchString))
            {
                selectedBeatmap = allBeatmaps.FirstOrDefault(b => b.ToString() == logMatchString);

                // Fallback: match difficulty inside [ ... ]
                if (selectedBeatmap == null)
                {
                    int bOpen = logMatchString.LastIndexOf('[');
                    int bClose = logMatchString.LastIndexOf(']');
                    if (bOpen >= 0 && bClose > bOpen)
                    {
                        string diff = logMatchString.Substring(bOpen + 1, bClose - bOpen - 1).Trim();
                        selectedBeatmap = allBeatmaps.FirstOrDefault(b => (string)b.DifficultyName == diff);
                    }
                }
            }

            // 3. Fallback: most recently played beatmap
            if (selectedBeatmap == null)
            {
                selectedBeatmap = allBeatmaps
                    .Where(b => b.LastPlayed != null)
                    .OrderByDescending(b => (DateTimeOffset)b.LastPlayed)
                    .FirstOrDefault();
            }

            if (selectedBeatmap == null)
            {
                throw new InvalidOperationException("Could not detect active beatmap. Please play or select a beatmap in osu!lazer first.");
            }

            dynamic beatmapSet = selectedBeatmap.BeatmapSet;
            if (beatmapSet == null)
            {
                throw new InvalidOperationException("BeatmapSet not found for selected beatmap.");
            }

            string fileHash = (string)selectedBeatmap.File.File.Hash;
            string relativeHashPath = Path.Combine(fileHash.Substring(0, 1), fileHash.Substring(0, 2), fileHash);

            return (selectedBeatmap, beatmapSet, relativeHashPath);
        }

        private static (Dictionary<string, List<string>> splitFiles, int hitObjectCount, List<int> objectsPerPart) SplitBeatmap(
            string osuFilePath, string originalFilename, string originalDifficulty, int numPieces, bool newMapset, string setSuffix)
        {
            var lines = File.ReadAllLines(osuFilePath).ToList();

            var otherSections = new List<string>();
            var hitObjects = new List<string>();
            bool inHitObjects = false;

            foreach (var line in lines)
            {
                if (line.Trim() == "[HitObjects]")
                {
                    inHitObjects = true;
                    otherSections.Add(line);
                    continue;
                }

                if (inHitObjects && line.Trim().StartsWith('[') && line.Trim() != "[HitObjects]")
                {
                    inHitObjects = false;
                }

                if (inHitObjects)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        hitObjects.Add(line);
                }
                else
                {
                    otherSections.Add(line);
                }
            }

            int totalObjects = hitObjects.Count;
            if (totalObjects == 0)
            {
                throw new InvalidOperationException("No hit objects found in the selected beatmap.");
            }

            if (totalObjects < numPieces)
            {
                throw new InvalidOperationException($"Not enough hit objects ({totalObjects}) to split into {numPieces} parts.");
            }

            int objectsPerPiece = totalObjects / numPieces;
            int remainder = totalObjects % numPieces;

            var splitFiles = new Dictionary<string, List<string>>();
            var objectsPerPart = new List<int>();

            string fileNameWithoutExt = Path.GetFileNameWithoutExtension(originalFilename);
            int currentIndex = 0;
            string setTag = newMapset ? $" {setSuffix}" : "";

            for (int i = 0; i < numPieces; i++)
            {
                int count = objectsPerPiece + (i < remainder ? 1 : 0);
                var pieceObjects = hitObjects.Skip(currentIndex).Take(count).ToList();
                currentIndex += count;
                objectsPerPart.Add(count);

                var partLines = new List<string>();
                string partSuffix = $"Part {i + 1}/{numPieces}";
                bool hasBeatmapSetId = false;

                foreach (var line in otherSections)
                {
                    if (newMapset && line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase))
                    {
                        string orig = line.Substring(6).Trim();
                        partLines.Add($"Title:{orig}{setTag}");
                    }
                    else if (newMapset && line.StartsWith("TitleUnicode:", StringComparison.OrdinalIgnoreCase))
                    {
                        string orig = line.Substring(13).Trim();
                        partLines.Add($"TitleUnicode:{orig}{setTag}");
                    }
                    else if (newMapset && line.StartsWith("BeatmapSetID:", StringComparison.OrdinalIgnoreCase))
                    {
                        hasBeatmapSetId = true;
                        partLines.Add("BeatmapSetID:-1");
                    }
                    else if (line.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
                    {
                        partLines.Add($"Version:{originalDifficulty} {partSuffix}");
                    }
                    else if (line.StartsWith("BeatmapID:", StringComparison.OrdinalIgnoreCase))
                    {
                        partLines.Add("BeatmapID:0");
                    }
                    else if (line.Trim() == "[HitObjects]")
                    {
                        partLines.Add(line);
                        partLines.AddRange(pieceObjects);
                    }
                    else
                    {
                        partLines.Add(line);
                    }
                }

                if (newMapset && !hasBeatmapSetId)
                {
                    int metaIdx = partLines.FindIndex(l => l.Trim() == "[Metadata]");
                    if (metaIdx >= 0)
                    {
                        partLines.Insert(metaIdx + 1, "BeatmapSetID:-1");
                    }
                }

                string partFilename = $"{fileNameWithoutExt}{setTag} Part {i + 1} of {numPieces}.osu";
                splitFiles[partFilename] = partLines;
            }

            return (splitFiles, totalObjects, objectsPerPart);
        }

        private static string PackageOsz(string storageDir, dynamic beatmapSet, string originalOsuFilename,
            Dictionary<string, List<string>> splitFiles, string? customOutputPath, bool newMapset, string setSuffix)
        {
            string stagingDir = Path.Combine(Path.GetTempPath(), "osu_splitter_staging_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stagingDir);

            string storageFilesDir = Path.Combine(storageDir, "files");

            // Copy assets from beatmap set into staging directory
            foreach (var f in beatmapSet.Files)
            {
                string fname = (string)f.Filename;

                // When creating a separate mapset, do NOT copy original .osu files
                if (newMapset && fname.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))
                    continue;

                string fhash = (string)f.File.Hash;
                string srcPath = Path.Combine(storageFilesDir, fhash.Substring(0, 1), fhash.Substring(0, 2), fhash);
                string destPath = Path.Combine(stagingDir, fname);

                if (File.Exists(srcPath))
                {
                    string? dir = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.Copy(srcPath, destPath, true);
                }
            }

            // Write split .osu files into staging directory
            foreach (var kvp in splitFiles)
            {
                string destPath = Path.Combine(stagingDir, kvp.Key);
                File.WriteAllLines(destPath, kvp.Value);
            }

            // Determine output osz path
            string setTag = newMapset ? $" {setSuffix}" : "";
            string defaultName = SanitizeFilename($"{Path.GetFileNameWithoutExtension(originalOsuFilename)}{setTag} (Split).osz");

            string oszPath;
            if (!string.IsNullOrEmpty(customOutputPath))
            {
                if (Directory.Exists(customOutputPath) || customOutputPath.EndsWith(Path.DirectorySeparatorChar.ToString()) || customOutputPath.EndsWith('/'))
                {
                    Directory.CreateDirectory(customOutputPath);
                    oszPath = Path.Combine(customOutputPath, defaultName);
                }
                else
                {
                    string? dir = Path.GetDirectoryName(customOutputPath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    oszPath = customOutputPath.EndsWith(".osz", StringComparison.OrdinalIgnoreCase) ? customOutputPath : customOutputPath + ".osz";
                }
            }
            else
            {
                oszPath = Path.Combine(Path.GetTempPath(), defaultName);
            }

            if (File.Exists(oszPath))
                File.Delete(oszPath);

            ZipFile.CreateFromDirectory(stagingDir, oszPath, CompressionLevel.Optimal, false);
            Directory.Delete(stagingDir, true);

            return oszPath;
        }

        private static bool TriggerLazerImport(string oszPath, string? procExePath)
        {
            string[] candidateExecutables = {
                procExePath ?? "",
                "osu!",
                "osu-lazer",
                "osu"
            };

            foreach (var exe in candidateExecutables)
            {
                if (string.IsNullOrWhiteSpace(exe))
                    continue;

                try
                {
                    var psi = new ProcessStartInfo(exe, $"\"{oszPath}\"")
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    using var p = Process.Start(psi);
                    if (p != null)
                    {
                        p.WaitForExit(6000);
                        if (p.ExitCode == 0)
                            return true;
                    }
                }
                catch { }
            }

            return false;
        }

        private static string SanitizeFilename(string? name)
        {
            if (string.IsNullOrEmpty(name))
                return "split";
            var invalidChars = Path.GetInvalidFileNameChars();
            return new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
        }

        private static void PrintSuccess(string message)
        {
            Console.ForegroundColor = ConsoleColor.Green;
            Console.Write("[✓] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }

        private static void PrintInfo(string message)
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write("[i] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }

        private static void PrintWarning(string message)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write("[!] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }

        private static void PrintError(string message)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write("[✗] ");
            Console.ResetColor();
            Console.WriteLine(message);
        }
    }
}
