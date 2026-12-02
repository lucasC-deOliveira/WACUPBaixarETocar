using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

internal sealed class DownloadQueue
{
    private static readonly object ipcGate = new object();
    private readonly string tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"WACUP\WACUP_Tools");
    private readonly string player = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"WACUP\wacup.exe");
    private static readonly object downloaderLock = new object();
    private const string DownloaderUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    private const string DownloaderChecksumsUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/SHA2-256SUMS";
    private readonly Func<bool> cancelled;
    private readonly Action<string> log;
    private IntPtr mainWindow;
    internal const int PlaylistLimit = 10;
    internal Action<string[]> PlaylistLoaded;
    internal Action<int> TrackPlaying;
    internal List<string> PreviewSources;
    internal int PreviewNextPosition;
    internal int StartIndex = -1;
    private int requestedIndex = -1;

    internal void JumpTo(int index)
    {
        Interlocked.Exchange(ref requestedIndex, index);
    }
    internal readonly Dictionary<string, string> Titles = new Dictionary<string, string>(StringComparer.Ordinal);
    private int navigation;

    internal void Navigate(int direction)
    {
        Interlocked.Exchange(ref navigation, direction);
    }

    internal DownloadQueue(Func<bool> cancelled, Action<string> log)
    {
        this.cancelled = cancelled;
        this.log = log;
    }

    private string EnsureDownloader()
    {
        lock (downloaderLock)
        {
            var installed = FindDownloader();
            if (installed != null) return installed;

            Directory.CreateDirectory(tools);
            string destination = Path.Combine(tools, "yt-dlp.exe");
            string pending = destination + "." + Guid.NewGuid().ToString("N") + ".pending";
            try
            {
                log("yt-dlp não encontrado. Baixando a versão oficial para Windows…");
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                byte[] checksums = DownloadSmallFile(DownloaderChecksumsUrl, 1024 * 1024);
                string checksum = FindOfficialChecksum(Encoding.UTF8.GetString(checksums));
                byte[] binary = DownloadSmallFile(DownloaderUrl, 100 * 1024 * 1024);
                if (binary.Length < 5 * 1024 * 1024 || binary[0] != (byte)'M' || binary[1] != (byte)'Z')
                    throw new InvalidDataException("O arquivo recebido não parece ser o executável Windows do yt-dlp.");

                string actual;
                using (var sha = SHA256.Create())
                    actual = BitConverter.ToString(sha.ComputeHash(binary)).Replace("-", "");
                if (!String.Equals(actual, checksum, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A verificação SHA-256 do yt-dlp não corresponde ao manifesto oficial.");

                CheckCancellation();
                File.WriteAllBytes(pending, binary);
                if (File.Exists(destination)) File.Replace(pending, destination, null);
                else File.Move(pending, destination);
                log("yt-dlp oficial instalado e verificado em " + destination);
                return destination;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                throw new InvalidOperationException(
                    "Não consegui preparar o yt-dlp automaticamente. Verifique a conexão com o GitHub ou baixe o executável oficial e salve como " + destination + ". Detalhe: " + error.Message, error);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }

    private string FindDownloader()
    {
        var candidates = new List<string> {
            Path.Combine(tools, "yt-dlp.exe"),
            Path.Combine(tools, "yt-dlp_x86.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yt-dlp.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "yt-dlp_x86.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "yt-dlp.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "yt-dlp_x86.exe")
        };
        string path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator))
        {
            if (String.IsNullOrWhiteSpace(folder)) continue;
            candidates.Add(Path.Combine(folder.Trim().Trim('"'), "yt-dlp.exe"));
            candidates.Add(Path.Combine(folder.Trim().Trim('"'), "yt-dlp_x86.exe"));
        }
        return candidates.FirstOrDefault(IsUsableDownloader);
    }

    private static bool IsUsableDownloader(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length < 5 * 1024 * 1024) return false;
            using (var stream = File.OpenRead(path)) return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch { return false; }
    }

    private byte[] DownloadSmallFile(string url, int maxLength)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "WACUPBaixarETocar/1.0";
        request.Timeout = 45000;
        request.ReadWriteTimeout = 45000;
        request.AllowAutoRedirect = true;
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var output = new MemoryStream())
        {
            if (response.ContentLength > maxLength)
                throw new InvalidDataException("O download do yt-dlp excedeu o tamanho esperado.");
            var buffer = new byte[65536];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                CheckCancellation();
                if (output.Length + read > maxLength)
                    throw new InvalidDataException("O download do yt-dlp excedeu o tamanho esperado.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
    }

    private static string FindOfficialChecksum(string manifest)
    {
        foreach (string line in manifest.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(line, @"^\s*([0-9a-fA-F]{64})\s+\*?yt-dlp\.exe\s*$");
            if (match.Success) return match.Groups[1].Value;
        }
        throw new InvalidDataException("O manifesto oficial não contém o SHA-256 de yt-dlp.exe.");
    }

    internal bool AutomaticEq;
    internal string ModelPath;
    internal string PlaylistTitle;
    private readonly PlaylistHistory history = new PlaylistHistory();
    private PlaylistHistory.Entry historyEntry;
    private bool markedHistory;
    private bool historyWarning;
    private AutoEqualizer equalizer;
    private IntPtr equalizerWindow;
    private int[] savedEqualizer;
    private string activeProfile;
    private string sessionFile;
    private readonly string trackCatalog = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WACUPBaixarETocar", "Faixas");
    private readonly Dictionary<string, string> libraryTracks = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> permanentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private List<string> uncatalogued = new List<string>();

    private sealed class Track
    {
        internal readonly string Path;
        internal readonly bool Temporary;
        internal Track(string path, bool temporary) { Path = path; Temporary = temporary; }
    }

    internal void Run(Uri url, string folder, int mode, string selectedCookies, bool listOnly)
    {
        try
        {
            if (!String.IsNullOrEmpty(selectedCookies) && IsYoutube(url.AbsoluteUri))
            {
                var cookies = ReadYoutubeCookies(selectedCookies);
                sessionFile = Path.GetTempFileName();
                File.WriteAllLines(sessionFile, cookies, new UTF8Encoding(false));
                log("Sessão do YouTube carregada para esta fila.");
            }
            if (listOnly)
            {
                var downloader = EnsureDownloader();
                PreviewSources = RemoveAdjacentDuplicates(ReadPlaylist(downloader, url, 1, out PreviewNextPosition));
                if (PreviewSources.Count == 0) throw new InvalidOperationException("A playlist não contém faixas disponíveis.");
                PublishPlaylist(PreviewSources);
                return;
            }
            if (AutomaticEq) equalizer = new AutoEqualizer(tools, log, ModelPath);
            RunQueue(url, folder, mode);
        }
        finally
        {
            if (equalizer != null)
            {
                try { RestoreEqualizer(); }
                catch (InvalidOperationException) { log("Não foi possível restaurar o EQ porque o WACUP não respondeu."); }
                equalizer.Dispose();
            }
            if (sessionFile != null)
            {
                File.Delete(sessionFile);
                sessionFile = null;
            }
        }
    }

    private static bool IsYoutube(string value)
    {
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.Host == "youtu.be" || uri.Host == "youtube.com" ||
            uri.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ReadYoutubeCookies(string path)
    {
        using (var reader = new StreamReader(path))
        {
            var header = reader.ReadLine();
            if (header != "# Netscape HTTP Cookie File" && header != "# HTTP Cookie File")
                throw new InvalidDataException("Selecione um arquivo cookies.txt no formato Netscape.");
            var result = new List<string> { "# Netscape HTTP Cookie File" };
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                bool httpOnly = line.StartsWith("#HttpOnly_", StringComparison.Ordinal);
                if (line.Length == 0 || (line[0] == '#' && !httpOnly)) continue;
                var fields = line.Split('\t');
                if (fields.Length != 7) continue;
                string domain = (httpOnly ? fields[0].Substring(10) : fields[0]).TrimStart('.');
                if (domain.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                    domain.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
                    domain.Equals("youtu.be", StringComparison.OrdinalIgnoreCase))
                    result.Add(line);
            }
            if (result.Count == 1) throw new InvalidDataException("O arquivo não contém cookies do YouTube.");
            return result;
        }
    }

    private void RunQueue(Uri url, string folder, int mode)
    {
        var downloader = EnsureDownloader();
        foreach (var file in new[] { player, Path.Combine(tools, "ffmpeg.exe"), Path.Combine(tools, "ffprobe.exe") })
            if (!File.Exists(file))
                throw new FileNotFoundException("Está faltando uma ferramenta necessária: " + file +
                    ". O auxiliar procurou na pasta de ferramentas do WACUP. Instale ou restaure o arquivo e tente novamente.");

        var window = OpenPlayer();
        mainWindow = window;
        equalizerWindow = window;
        // WACUP may restore its previous playlist and autoplay it at startup.
        // Stop and clear that restored playback before any network or library work.
        ClearPlayerPlaylist(window);
        IndexLibrary(folder);
        if (mode == 0)
        {
            Directory.CreateDirectory(folder);
            var track = Download(downloader, url.AbsoluteUri, folder, false);
            if (equalizer != null) equalizer.Classify(track.Path);
            int slot = ReadPlayer(window, 124, 0);
            SendTrack(track.Path, "/ENQUEUE");
            StartQueuedTrack(window, slot, slot + 1, track.Path);
            if (equalizer != null)
            {
                int unused;
                WaitTrack(window, slot, slot + 1, track.Path, 0, 1, false, new Dictionary<int, Track>(), out unused);
            }
            return;
        }

        var stateFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WACUPBaixarETocar", "Filas");
        Directory.CreateDirectory(stateFolder);
        string key;
        using (var sha = SHA256.Create())
            key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(url.AbsoluteUri + "\n" + Path.GetFullPath(folder) + "\n" + mode + "\n" + PlaylistLimit + "\npaged"))).Replace("-", "");
        var stateFile = Path.Combine(stateFolder, key + ".txt");
        using (new FileStream(stateFile + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            int repeat = ReadPlayer(window, 251, 0);
            int shuffle = ReadPlayer(window, 250, 0);
            try
            {
                if (repeat > 0) ReadPlayer(window, 253, 0);
                if (shuffle > 0) ReadPlayer(window, 252, 0);
                RunPlaylist(downloader, url, folder, mode, stateFile, window);
            }
            finally
            {
                try
                {
                    if (repeat > 0 && ReadPlayer(window, 251, 0) == 0) ReadPlayer(window, 253, repeat);
                    if (shuffle > 0 && ReadPlayer(window, 250, 0) == 0) ReadPlayer(window, 252, shuffle);
                }
                catch (InvalidOperationException) { log("Não foi possível restaurar os modos do WACUP após fechar o player."); }
            }
        }
    }

    private void RunPlaylist(string downloader, Uri url, string folder, int mode, string stateFile, IntPtr window)
    {
        var sources = new List<string>();
        int index = 0;
        int nextPosition = 0;
        if (File.Exists(stateFile))
        {
            var lines = File.ReadAllLines(stateFile);
            if (lines.Length > 1 && Int32.TryParse(lines[0], out index) && index >= 0 && index <= lines.Length - 1)
            {
                for (int i = 1; i < lines.Length; i++)
                {
                    int checkpoint;
                    if (lines[i].StartsWith("#") && Int32.TryParse(lines[i].Substring(1), out checkpoint))
                        index = checkpoint;
                    else if (lines[i].StartsWith("+") && Int32.TryParse(lines[i].Substring(1), out checkpoint))
                        nextPosition = checkpoint;
                    else if (lines[i].StartsWith("@"))
                    {
                        int separator = lines[i].IndexOf('\t');
                        if (separator > 1) Titles[lines[i].Substring(1, separator - 1)] = lines[i].Substring(separator + 1);
                    }
                    else if (lines[i].StartsWith("https://") || lines[i].StartsWith("http://"))
                        sources.Add(lines[i]);
                }
                if (index < 0 || index > sources.Count) throw new IOException("A posição da fila salva é inválida.");
                log("Playlist recuperada. Retomando da faixa " + (index + 1) + ".");
            }
        }
        if (sources.Count == 0)
        {
            index = 0;
            if (PreviewSources != null)
            {
                sources = new List<string>(PreviewSources);
                nextPosition = PreviewNextPosition;
            }
            else sources = RemoveAdjacentDuplicates(ReadPlaylist(downloader, url, 1, out nextPosition));
            if (sources.Count == 0) throw new InvalidOperationException("A playlist não contém faixas disponíveis.");
            SaveQueue(stateFile, sources, index);
            SavePage(stateFile, new List<string>(), nextPosition);
        }

        Directory.CreateDirectory(folder);
        if (StartIndex >= 0 && StartIndex < sources.Count && mode >= 2)
        {
            index = StartIndex;
            SaveQueue(stateFile, sources, index);
        }
        PublishPlaylist(sources, mode >= 2 ? index : -1);
        var playlistId = System.Web.HttpUtility.ParseQueryString(url.Query)["list"];
        if (String.IsNullOrEmpty(playlistId) || !Regex.IsMatch(playlistId, @"^[A-Za-z0-9_-]{1,80}$")) playlistId = "WACUP";
        var playlistPath = Path.Combine(folder, "Playlist-" + playlistId + "-" + Path.GetFileNameWithoutExtension(stateFile).Substring(0, 8) + ".m3u8");
        try
        {
            historyEntry = history.Open(Path.GetFileNameWithoutExtension(stateFile), PlaylistTitle, url, folder, mode, playlistPath);
        }
        catch (Exception error) { ReportHistoryError(error); }
        var playlistItems = new List<string>(sources);
        if (index > 0 && File.Exists(playlistPath))
        {
            var savedItems = File.ReadAllLines(playlistPath);
            if (savedItems.Length > 0 && savedItems[0] == "#EXTM3U")
                for (int i = 0; i < Math.Min(playlistItems.Count, savedItems.Length - 1); i++) playlistItems[i] = savedItems[i + 1];
        }
        if (mode == 1)
        {
            Directory.CreateDirectory(folder);
            var saved = new List<string>();
            for (int i = 0; i < sources.Count; i++)
            {
                var track = DownloadAt(downloader, sources, i, folder, false);
                saved.Add(track.Path);
                playlistItems[i] = track.Path;
            }
            SavePlaylist(playlistPath, playlistItems);
            ClearPlayerPlaylist(window);
            for (int i = 0; i < saved.Count; i++)
            {
                CheckCancellation();
                SendTrack(saved[i], "/ENQUEUE");
            }
            WaitForQueuedTracks(window, saved);
        }
        else
        {
            if (mode == 3) folder = Path.Combine(folder, "WACUP-Faixas-" + Path.GetFileNameWithoutExtension(stateFile).Substring(0, 16));
            Directory.CreateDirectory(folder);
            if (index == sources.Count && nextPosition > 0)
                ExtendPlaylist(downloader, url, sources, playlistItems, stateFile, index, ref nextPosition);
            if (index < sources.Count)
            {
                var prepared = new Dictionary<int, Track>();
                var played = new Dictionary<int, Track>();
                for (int i = 0; i < playlistItems.Count; i++)
                    if (Path.IsPathRooted(playlistItems[i]) && File.Exists(playlistItems[i]))
                        played[i] = new Track(playlistItems[i], false);
                bool followPlayer = false;
                var track = DownloadAt(downloader, sources, index, folder, mode == 3);
                if (equalizer != null) equalizer.Classify(track.Path);
                ClearPlayerPlaylist(window);
                while (index < sources.Count)
                {
                    CheckCancellation();
                    int expectedCount = ReadPlayer(window, 124, 0);
                    int slot = expectedCount;
                    if (followPlayer)
                    {
                        slot = ReadPlayer(window, 125, 0);
                        if (slot < 0 || slot >= expectedCount ||
                            !String.Equals(ReadPlaylistPath(window, slot), track.Path, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("A faixa selecionada no WACUP mudou. A posição da fila foi preservada.");
                    }
                    else
                    {
                        SendTrack(track.Path, "/ENQUEUE");
                        expectedCount++;
                        StartQueuedTrack(window, slot, expectedCount, track.Path);
                    }
                    played[index] = track;
                    Exception pageError = null;
                    try { ExtendPlaylist(downloader, url, sources, playlistItems, stateFile, index, ref nextPosition); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception error) { pageError = error; }
                    PublishPlaylist(sources, index);
                    if (TrackPlaying != null) TrackPlaying(index);
                    int nextIndex = index + 1;
                    var next = pageError == null && nextIndex < sources.Count && !prepared.ContainsKey(nextIndex)
                        ? Task.Run(() => DownloadAt(downloader, sources, nextIndex, folder, mode == 3))
                        : null;
                    int outcome, jumpTo;
                    try { outcome = WaitTrack(window, slot, expectedCount, track.Path, index, sources.Count, followed: followPlayer, played: played, jumpTo: out jumpTo); }
                    catch
                    {
                        if (next != null) try { next.GetAwaiter().GetResult(); } catch (Exception error) { log(error.Message); }
                        throw;
                    }
                    if (outcome == 2)
                    {
                        if (next != null) try { next.GetAwaiter().GetResult(); } catch (Exception error) { log(error.Message); }
                        throw new InvalidOperationException("Fim da faixa não confirmado. Arquivo mantido: " + track.Path);
                    }
                    playlistItems[index] = track.Temporary ? sources[index] : track.Path;
                    SavePlaylist(playlistPath, playlistItems);
                    int target = outcome == 3 || outcome == 4 ? jumpTo : outcome < 0 ? index - 1 : nextIndex;
                    followPlayer = outcome == 4;
                    if (followPlayer) log("WACUP sincronizado com a faixa " + (target + 1) + ".");
                    if (!followPlayer)
                    {
                        if (outcome != 0)
                            log(outcome == 3 ? "Indo para a faixa " + (target + 1) + "." : outcome < 0 ? "Voltando à faixa anterior." : "Pulando para a próxima faixa.");
                        StopPlaybackAndWait(window);
                    }
                    try
                    {
                        if (track.Temporary && String.Equals(Path.GetDirectoryName(Path.GetFullPath(track.Path)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                            DeleteTemporaryTrack(window, slot, track.Path);
                    }
                    finally
                    {
                        if (next != null)
                        {
                            try { prepared[nextIndex] = next.GetAwaiter().GetResult(); }
                            catch
                            {
                                SaveQueue(stateFile, sources, target);
                                throw;
                            }
                        }
                    }
                    SaveQueue(stateFile, sources, target);
                    if (pageError != null) throw pageError;
                    index = target;
                    if (index >= sources.Count) break;
                    if (followPlayer) track = played[index];
                    else if (prepared.TryGetValue(index, out track)) prepared.Remove(index);
                    else track = DownloadAt(downloader, sources, index, folder, mode == 3);
                    if (equalizer != null) equalizer.Classify(track.Path);
                }
            }
            if (mode == 3 && Directory.GetFileSystemEntries(folder).Length == 0) Directory.Delete(folder);
        }
        SavePlaylist(playlistPath, playlistItems);
        CheckCancellation();
        ClearPlayerPlaylist(window);
        log("Playlist do WACUP limpa. Arquivo salvo: " + playlistPath);
        File.Delete(stateFile);

    }

    private void ClearPlayerPlaylist(IntPtr window)
    {
        CheckCancellation();
        // A new queue (or a resumed queue after an IPC timeout) must not enqueue
        // another decoder while the previous track is still stopping.
        if (ReadPlayer(window, 104, 0) != 0) StopPlaybackAndWait(window);
        ReadPlayer(window, 101, 0); // IPC_DELETE, current playlist only.
        if (ReadPlayer(window, 124, 0) != 0)
            throw new InvalidOperationException("O WACUP não confirmou a limpeza da lista de reprodução.");
    }

    private void StopPlaybackAndWait(IntPtr window)
    {
        if (ReadPlayer(window, 104, 0) != 0)
            SendPlayerMessage(window, 0x111, 40047, 0); // WINAMP_BUTTON4.

        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            CheckCancellation();
            if (ReadPlayerStatus(window, 104, 0) == 0)
            {
                // Give output plugins time to drain the previous track's buffered audio
                // before the next /ENQPLAY command starts another decoder.
                Thread.Sleep(300);
                return;
            }
            Thread.Sleep(150);
        }
        throw new InvalidOperationException("O WACUP não confirmou a parada da faixa atual; a próxima faixa não foi iniciada.");
    }

    private void StartQueuedTrack(IntPtr window, int slot, int expectedCount, string path)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (ReadPlayerStatus(window, 124, 0) != expectedCount)
        {
            CheckCancellation();
            if (DateTime.UtcNow >= deadline)
                throw new InvalidOperationException("O WACUP não confirmou a faixa na playlist; ela não foi iniciada.");
            Thread.Sleep(200);
        }
        if (!String.Equals(ReadPlaylistPath(window, slot), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A faixa enviada não apareceu na posição esperada; a reprodução foi interrompida.");

        ReadPlayer(window, 121, slot); // IPC_SETPLAYLISTPOS.
        ReadPlayer(window, 102, 0); // IPC_STARTPLAY.
    }

    private void WaitForQueuedTracks(IntPtr window, List<string> tracks)
    {
        int count = tracks.Count;
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (ReadPlayerStatus(window, 124, 0) != count)
        {
            CheckCancellation();
            if (DateTime.UtcNow >= deadline) throw new InvalidOperationException("O WACUP não confirmou a fila carregada.");
            Thread.Sleep(800);
        }
        ReadPlayer(window, 121, 0); // IPC_SETPLAYLISTPOS.
        ReadPlayer(window, 102, 0); // IPC_STARTPLAY.
        deadline = DateTime.UtcNow.AddSeconds(15);
        bool seen = false, nearEnd = false;
        int current = -1;
        while (true)
        {
            CheckCancellation();
            if (ReadPlayerStatus(window, 124, 0) != count)
                throw new InvalidOperationException("A lista do WACUP mudou durante a reprodução.");
            int state = ReadPlayerStatus(window, 104, 0);
            int position = ReadPlayerStatus(window, 125, 0);
            if (state == 1 || state == 3)
            {
                seen = true;
                MarkHistoryPlayed();
                if (position != current)
                {
                    current = position;
                    if (current >= 0 && current < count) ApplyEqualizer(tracks[current]);
                    if (TrackPlaying != null) TrackPlaying(current);
                }
                int duration = ReadPlayerStatus(window, 105, 2);
                int elapsed = ReadPlayerStatus(window, 105, 0);
                nearEnd = position == count - 1 && duration > 0 && elapsed >= 0 && duration - elapsed <= 1200;
            }
            else if (seen)
            {
                if (nearEnd) return;
                throw new InvalidOperationException("A reprodução parou antes do fim da playlist. A lista foi mantida.");
            }
            else if (DateTime.UtcNow >= deadline)
                throw new InvalidOperationException("O WACUP não iniciou a reprodução da playlist.");
            Thread.Sleep(800);
        }
    }

    private void RecordHistoryTrack(string path, bool created)
    {
        if (historyEntry == null) return;
        try { history.RecordTrack(historyEntry, path, created); }
        catch (Exception error) { ReportHistoryError(error); }
    }

    private void MarkHistoryPlayed()
    {
        if (historyEntry == null || markedHistory) return;
        markedHistory = true;
        try { history.MarkPlayed(historyEntry); }
        catch (Exception error) { ReportHistoryError(error); }
    }

    private void ReportHistoryError(Exception error)
    {
        if (historyWarning) return;
        historyWarning = true;
        log("Histórico indisponível: " + error.Message);
    }

    private void ApplyEqualizer(string path)
    {
        if (equalizer == null) return;
        var profile = equalizer.Classify(path);
        if (profile == activeProfile) return;
        if (String.IsNullOrEmpty(profile))
        {
            RestoreEqualizer();
            return;
        }

        try
        {
            if (savedEqualizer == null)
            {
                var baseline = new int[13];
                for (int i = 0; i < baseline.Length; i++)
                {
                    baseline[i] = ReadPlayer(equalizerWindow, 127, i);
                    if (baseline[i] < 0 || baseline[i] > 63)
                        throw new InvalidOperationException("O WACUP não informou os valores do equalizador.");
                }
                savedEqualizer = baseline;
            }
            var preset = equalizer.GetPreset(profile);
            SetEqualizerValue(12, 0);
            for (int i = 0; i < preset.BandsDb.Length; i++) SetEqualizerValue(i, EncodeEqualizerDb(preset.BandsDb[i]));
            SetEqualizerValue(10, EncodeEqualizerDb(preset.PreampDb));
            SetEqualizerValue(11, 1);
            activeProfile = profile;
            log("EQ automático: " + profile + ".");
        }
        catch (InvalidOperationException error)
        {
            log("EQ automático: " + error.Message);
            try { RestoreEqualizer(); } catch (InvalidOperationException) { }
        }
    }

    private static int EncodeEqualizerDb(double value)
    {
        return Math.Max(0, Math.Min(63, 31 - (int)Math.Round(value * 63.0 / 40)));
    }

    private void SetEqualizerValue(int band, int value)
    {
        ReadPlayer(equalizerWindow, 128, unchecked((int)0xDB000000) | (band << 16) | value);
    }

    private void RestoreEqualizer()
    {
        if (savedEqualizer == null) return;
        for (int i = 0; i < savedEqualizer.Length; i++) SetEqualizerValue(i, savedEqualizer[i]);
        savedEqualizer = null;
        activeProfile = null;
    }

    private static void SavePlaylist(string path, List<string> entries)
    {
        var lines = new List<string> { "#EXTM3U" };
        lines.AddRange(entries);
        File.WriteAllLines(path, lines, new UTF8Encoding(true));
    }

    private void SaveQueue(string stateFile, List<string> sources, int index)
    {
        if (File.Exists(stateFile))
        {
            File.AppendAllText(stateFile, "#" + index + Environment.NewLine);
            return;
        }
        var lines = new List<string> { "0" };
        lines.AddRange(sources);
        foreach (string source in sources)
        {
            string title;
            if (Titles.TryGetValue(source, out title))
                lines.Add("@" + source + "\t" + title.Replace('\r', ' ').Replace('\n', ' '));
        }
        File.WriteAllLines(stateFile, lines);
    }

    private List<string> ReadPlaylist(string downloader, Uri url, int first, out int nextPosition)
    {
        var sources = new List<string>();
        nextPosition = 0;
        {
            var json = RunTool(downloader, new[] { "--ignore-config", "--yes-playlist", "--flat-playlist", "--playlist-items", first + ":" + (first + PlaylistLimit - 1), "--dump-single-json", "--encoding", "utf-8", "--", url.AbsoluteUri }, true);
            var serializer = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
            var root = serializer.Deserialize<Dictionary<string, object>>(json.TrimStart('\uFEFF'));
            object titleValue;
            if (String.IsNullOrWhiteSpace(PlaylistTitle) && root.TryGetValue("title", out titleValue))
                PlaylistTitle = titleValue as string;
            object entries;
            if (!root.TryGetValue("entries", out entries))
            {
                if (first == 1) sources.Add(url.AbsoluteUri);
                object title;
                if (root.TryGetValue("title", out title) && title is string) Titles[url.AbsoluteUri] = (string)title;
            }
            else
            {
                int examined = 0;
                foreach (var row in (IEnumerable)entries)
                {
                    var entry = row as Dictionary<string, object>;
                    object value;
                    Uri source;
                    if (examined == PlaylistLimit) break;
                    examined++;
                    if (entry == null) continue;
                    int before = sources.Count;
                    if (entry.TryGetValue("url", out value) && Uri.TryCreate(value as string, UriKind.Absolute, out source) &&
                        (source.Scheme == "https" || source.Scheme == "http"))
                        sources.Add(source.AbsoluteUri);
                    else
                    {
                        object extractor;
                        if (entry.TryGetValue("ie_key", out extractor) && Object.Equals(extractor, "Youtube") &&
                            entry.TryGetValue("id", out value) && System.Text.RegularExpressions.Regex.IsMatch(value as string ?? "", @"^[A-Za-z0-9_-]{11}$"))
                            sources.Add("https://www.youtube.com/watch?v=" + (string)value);
                    }
                    object title;
                    if (sources.Count > before && entry.TryGetValue("title", out title) && title is string)
                        Titles[sources[sources.Count - 1]] = (string)title;
                }
                nextPosition = examined == PlaylistLimit ? first + examined : 0;
            }
        }
        return sources;
    }

    private void ExtendPlaylist(string downloader, Uri url, List<string> sources, List<string> playlistItems,
                                string stateFile, int index, ref int nextPosition)
    {
        while (nextPosition > 0 && sources.Count - index - 1 < PlaylistLimit)
        {
            int followingPosition;
            var page = ReadPlaylist(downloader, url, nextPosition, out followingPosition);
            var joined = new List<string>();
            if (sources.Count > 0) joined.Add(sources[sources.Count - 1]);
            joined.AddRange(page);
            var additions = RemoveAdjacentDuplicates(joined);
            if (sources.Count > 0) additions.RemoveAt(0);
            SavePage(stateFile, additions, followingPosition);
            sources.AddRange(additions);
            playlistItems.AddRange(additions);
            nextPosition = followingPosition;
        }
    }

    private void SavePage(string stateFile, List<string> sources, int nextPosition)
    {
        var lines = new List<string>();
        foreach (string source in sources)
        {
            lines.Add(source);
            string title;
            if (Titles.TryGetValue(source, out title))
                lines.Add("@" + source + "\t" + title.Replace('\r', ' ').Replace('\n', ' '));
        }
        lines.Add("+" + nextPosition);
        File.AppendAllLines(stateFile, lines);
    }

    private void PublishPlaylist(List<string> sources, int index = -1)
    {
        if (PlaylistLoaded == null) return;
        var titles = new string[Math.Min(sources.Count, index + 1 + PlaylistLimit)];
        for (int i = 0; i < titles.Length; i++)
        {
            string title;
            titles[i] = Titles.TryGetValue(sources[i], out title) && !String.IsNullOrWhiteSpace(title)
                ? title : YoutubeId(sources[i]) ?? sources[i];
        }
        PlaylistLoaded(titles);
    }

    private Track DownloadAt(string downloader, List<string> sources, int index, string folder, bool temporary)
    {
        log(String.Format("Faixa {0}/{1}", index + 1, sources.Count));
        var track = Download(downloader, sources[index], folder, temporary);
        return track;
    }

    private Track Download(string downloader, string source, string folder, bool temporary)
    {
        string id = YoutubeId(source);
        string existing = FindLocalTrack(id);
        if (existing != null)
        {
            RecordHistoryTrack(existing, false);
            log("Reutilizando da biblioteca: " + Path.GetFileName(existing));
            return new Track(existing, false);
        }
        var alreadyPresent = new HashSet<string>(Directory.EnumerateFiles(folder), StringComparer.OrdinalIgnoreCase);
        var output = RunTool(downloader, new[] {
            "--ignore-config", "--no-playlist", "--windows-filenames", "--no-overwrites",
            "--ffmpeg-location", tools, "-f", "bestaudio/best", "--extract-audio", "--audio-format", "mp3",
            "--embed-metadata", "--embed-thumbnail", "--no-simulate", "--newline", "--progress",
            "--encoding", "utf-8", "--print", "after_move:WACUP_FILE:%(filepath)s",
            "-P", folder, "-o", "%(title).120B [%(id).40B].%(ext)s", "--", source
        }, false);
        string track = null;
        foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            if (line.StartsWith("WACUP_FILE:", StringComparison.Ordinal)) track = line.Substring(11);
        if (String.IsNullOrEmpty(track) || !File.Exists(track))
            throw new IOException("O download terminou sem indicar um arquivo de áudio.");
        bool canDelete = temporary && !alreadyPresent.Contains(track) && !permanentPaths.Contains(track);
        if (!temporary)
        {
            RegisterTrack(track, id, false);
            RememberLocalTrack(id, track);
            RecordHistoryTrack(track, !alreadyPresent.Contains(track));
        }
        if (canDelete) RecordHistoryTrack(track, true);
        return new Track(track, canDelete);
    }

    private static string YoutubeId(string text)
    {
        Uri uri;
        if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || !IsYoutube(text)) return null;
        string id = uri.Host == "youtu.be" ? uri.AbsolutePath.Trim('/') : null;
        if (uri.Host != "youtu.be")
        {
            var segment = Regex.Match(uri.AbsolutePath, @"^/(?:shorts|live|embed)/([A-Za-z0-9_-]{11})/?$");
            if (segment.Success) id = segment.Groups[1].Value;
            else
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                id = query["v"];
            }
        }
        return id != null && Regex.IsMatch(id, @"^[A-Za-z0-9_-]{11}$") ? id : null;
    }

    private void IndexLibrary(string folder)
    {
        var state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WACUP");
        var export = Path.Combine(Path.GetTempPath(), "wacup-library-" + Guid.NewGuid().ToString("N") + ".m3u8");
        try
        {
            using (var process = Process.Start(new ProcessStartInfo(player, "/EXPORTLIBRARY m3u8 " + Quote(export)) { UseShellExecute = false }))
            {
                for (int attempt = 0; attempt < 12 && !File.Exists(export) && !process.HasExited; attempt++)
                {
                    CheckCancellation();
                    Thread.Sleep(150);
                }
                IndexPlaylist(export);
                if (!File.Exists(export)) log("Exportação da biblioteca indisponível. Conferindo playlist salva e pastas de download.");
            }
        }
        catch (IOException) { log("Não foi possível ler a exportação da biblioteca."); }
        finally { if (File.Exists(export)) File.Delete(export); }
        IndexPlaylist(Path.Combine(state, "winamp.m3u8"));
        IndexDirectory(folder);
        var defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "WACUP Downloads");
        if (!String.Equals(folder, defaultFolder, StringComparison.OrdinalIgnoreCase)) IndexDirectory(defaultFolder);
    }

    private void IndexPlaylist(string path)
    {
        if (!File.Exists(path)) return;
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            string candidate = line.Trim().Trim('"');
            if (Path.IsPathRooted(candidate)) RegisterTrack(candidate, null, true);
        }
    }

    private void IndexDirectory(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var path in Directory.EnumerateFiles(folder)) RegisterTrack(path, null, false);
    }

    private void RegisterTrack(string path, string id, bool probe)
    {
        if (!Regex.IsMatch(Path.GetExtension(path), @"^\.(mp3|m4a|flac|ogg|opus|wav|aac|wma|aiff|mp4|mka)$", RegexOptions.IgnoreCase) ||
            !File.Exists(path)) return;
        path = Path.GetFullPath(path);
        if (!permanentPaths.Add(path)) return;
        if (id == null)
        {
            var suffix = Regex.Match(Path.GetFileNameWithoutExtension(path), @"\[([A-Za-z0-9_-]{11})\]$");
            if (suffix.Success) id = suffix.Groups[1].Value;
        }
        if (id != null && !libraryTracks.ContainsKey(id)) libraryTracks.Add(id, path);
        if (id == null && probe) uncatalogued.Add(path);
    }

    private string FindLocalTrack(string id)
    {
        if (id == null) return null;
        string path;
        if (libraryTracks.TryGetValue(id, out path) && File.Exists(path))
        {
            RememberLocalTrack(id, path);
            return path;
        }
        var entry = Path.Combine(trackCatalog, id + ".txt");
        if (File.Exists(entry))
        {
            path = File.ReadAllText(entry);
            if (Path.IsPathRooted(path) && File.Exists(path))
            {
                RegisterTrack(path, id, false);
                return path;
            }
        }
        foreach (var candidate in uncatalogued)
        {
            CheckCancellation();
            var info = new ProcessStartInfo(Path.Combine(tools, "ffprobe.exe"),
                "-v error -show_entries format_tags=purl,comment,description -of default=nw=1 " + Quote(candidate))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (var process = Process.Start(info))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                if (!process.WaitForExit(1800)) { process.Kill(); continue; }
                foreach (string line in output.GetAwaiter().GetResult().Split('\n'))
                {
                    var match = Regex.Match(line, @"https://[^\s]+");
                    var found = match.Success ? YoutubeId(match.Value.Trim()) : null;
                    if (found != null && !libraryTracks.ContainsKey(found)) libraryTracks.Add(found, candidate);
                }
            }
        }
        uncatalogued.Clear();
        if (!libraryTracks.TryGetValue(id, out path) || !File.Exists(path)) return null;
        RememberLocalTrack(id, path);
        return path;
    }

    private void RememberLocalTrack(string id, string path)
    {
        if (id == null || !File.Exists(path)) return;
        try
        {
            Directory.CreateDirectory(trackCatalog);
            File.WriteAllText(Path.Combine(trackCatalog, id + ".txt"), Path.GetFullPath(path));
        }
        catch (IOException) { log("Não foi possível atualizar o catálogo local desta faixa."); }
        catch (UnauthorizedAccessException) { log("Não foi possível gravar o catálogo local desta faixa."); }
    }

    private void CheckCancellation()
    {
        if (cancelled()) throw new OperationCanceledException();
    }

    private string RunTool(string file, IEnumerable<string> args, bool captureJson)
    {
        CheckCancellation();
        var command = new List<string> { "--retries", "0", "--extractor-retries", "0" };
        var arguments = new List<string>(args);
        if (sessionFile != null && arguments.Count > 0 && IsYoutube(arguments[arguments.Count - 1]))
        {
            command.Add("--cookies");
            command.Add(Quote(sessionFile));
        }
        foreach (var value in arguments) command.Add(Quote(value));
        var output = new StringBuilder();
        bool rateLimited = false, requiresSignIn = false;
        using (var process = new Process())
        {
            process.StartInfo = new ProcessStartInfo(file, String.Join(" ", command)) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                if (e.Data == null) return;
                if (captureJson || e.Data.StartsWith("WACUP_FILE:", StringComparison.Ordinal)) output.AppendLine(e.Data);
                else if (e.Data.Length > 0) log(e.Data);
            };
            process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e) {
                if (String.IsNullOrWhiteSpace(e.Data)) return;
                if (e.Data.IndexOf("HTTP Error 429", StringComparison.OrdinalIgnoreCase) >= 0) rateLimited = true;
                if (e.Data.IndexOf("confirm you", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    e.Data.IndexOf("not a bot", StringComparison.OrdinalIgnoreCase) >= 0) requiresSignIn = true;
                log(e.Data);
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            while (!process.WaitForExit(200))
            {
                if (cancelled())
                {
                    log("Parando a fila após a operação em andamento...");
                    break;
                }
            }
            process.WaitForExit();
            CheckCancellation();
            if (process.ExitCode != 0)
            {
                if (requiresSignIn)
                    throw new InvalidOperationException("O YouTube pediu verificação antes de liberar o áudio. A fila foi interrompida. Confira a opção Usar sessão do YouTube e teste um único link no modo Uma faixa.");
                if (rateLimited)
                    throw new InvalidOperationException("O YouTube limitou as solicitações (HTTP 429). A fila foi interrompida. Aguarde e teste um único link antes de retomar a playlist.");
                throw new InvalidOperationException("A operação do yt-dlp falhou. Confira o registro acima.");
            }
        }
        return output.ToString();
    }

    internal static string Quote(string value)
    {
        return "\"" + System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)", m =>
            m.Groups[1].Value + m.Groups[1].Value + (m.Groups[2].Length == 0 ? "" : "\\\"")) + "\"";
    }

    private void SendTrack(string track, string action)
    {
        using (var process = Process.Start(new ProcessStartInfo(player, action + " " + Quote(track)) { UseShellExecute = false }))
        {
            if (process.WaitForExit(800) && process.ExitCode != 0)
                throw new InvalidOperationException("O WACUP rejeitou a faixa: " + track);
        }
        log("Enviado ao WACUP: " + track);
    }

    internal int TogglePlaybackPause()
    {
        bool running;
        var window = FindPlayerWindow(out running);
        if (window == IntPtr.Zero) return 0;
        mainWindow = window;

        const int Playing = 1, Paused = 3;
        int state = ReadPlayerStatus(window, 104, 0);
        if (state == 0)
        {
            SendPlayerMessage(window, 0x111, 40045, 0); // WINAMP_BUTTON2: Play.
            for (int attempt = 0; attempt < 12; attempt++)
            {
                Thread.Sleep(100);
                int started = ReadPlayerStatus(window, 104, 0);
                if (started == Playing || started == Paused) return started;
            }
            return 0;
        }
        if (state != Playing && state != Paused) return state;

        SendPlayerMessage(window, 0x111, 40046, 0); // WINAMP_BUTTON3.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            int updated = ReadPlayerStatus(window, 104, 0);
            if (updated != state) return updated;
            Thread.Sleep(50);
        }
        return state;
    }

    internal int GetPlaybackState()
    {
        bool running;
        var window = FindPlayerWindow(out running);
        if (window == IntPtr.Zero) return 0;
        mainWindow = window;
        return ReadPlayerStatus(window, 104, 0);
    }

    internal bool NavigatePlayer(int direction)
    {
        bool running;
        var window = FindPlayerWindow(out running);
        if (window == IntPtr.Zero) return false;
        mainWindow = window;
        SendPlayerMessage(window, 0x111, direction < 0 ? 40044 : 40048, 0); // Previous / Next.
        return true;
    }

    internal int RestartCurrentTrack()
    {
        bool running;
        var window = FindPlayerWindow(out running);
        if (window == IntPtr.Zero) return 0;
        mainWindow = window;
        int state = ReadPlayerStatus(window, 104, 0);
        if (state == 0) return 0;
        IntPtr result = SendPlayerMessage(window, 0x400, 0, 106); // IPC_JUMPTOTIME: seek to 0 ms.
        if (result.ToInt64() == -1) return 0;
        return ReadPlayerStatus(window, 104, 0);
    }

    private IntPtr OpenPlayer()
    {
        bool running;
        var window = FindPlayerWindow(out running);
        if (window != IntPtr.Zero) return window;
        if (!running)
        {
            log("Abrindo o WACUP…");
            using (Process.Start(new ProcessStartInfo(FindLaunchShortcut() ?? player) {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(player),
                WindowStyle = ProcessWindowStyle.Normal
            })) {}
        }
        else log("Aguardando a janela do WACUP…");

        var deadline = DateTime.UtcNow.AddSeconds(25);
        while (DateTime.UtcNow < deadline)
        {
            CheckCancellation();
            window = FindPlayerWindow(out running);
            if (window != IntPtr.Zero) return window;
            Thread.Sleep(250);
        }
        throw new InvalidOperationException("O WACUP não abriu a janela principal. Verifique se o Windows ou o player está mostrando uma mensagem de inicialização.");
    }

    private static string FindLaunchShortcut()
    {
        foreach (var location in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory })
        {
            var root = Environment.GetFolderPath(location);
            foreach (string subfolder in new[] { "WACUP", "" })
            {
                var shortcut = Path.Combine(root, subfolder, "WACUP (32-bit).lnk");
                if (File.Exists(shortcut)) return shortcut;
            }
        }
        return null;
    }

    private IntPtr FindPlayerWindow(out bool running)
    {
        running = false;
        var alternate = Path.Combine(Path.GetDirectoryName(player), "winamp.exe");
        foreach (string name in new[] { "wacup", "winamp" })
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                foreach (var process in processes)
                {
                    string executable;
                    try { executable = process.MainModule.FileName; }
                    catch (System.ComponentModel.Win32Exception) { continue; }
                    catch (InvalidOperationException) { continue; }
                    if (!String.Equals(executable, player, StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(executable, alternate, StringComparison.OrdinalIgnoreCase)) continue;
                    running = true;
                    var window = FindWindow(process.Id);
                    if (window != IntPtr.Zero) return window;
                    if (process.MainWindowTitle.IndexOf("WACUP Core Loading Error", StringComparison.OrdinalIgnoreCase) >= 0)
                        throw new InvalidOperationException("O WACUP abriu com erro ao carregar o núcleo. Feche o aviso e abra o WACUP pelo menu Iniciar antes de tentar novamente.");
                }
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        return IntPtr.Zero;
    }

    private static bool PlaybackWrapped(bool nearEnd, int previousElapsed, int elapsed)
    {
        return nearEnd && elapsed >= 0 && elapsed <= 1000 && previousElapsed - elapsed > 1000;
    }

    private static List<string> RemoveAdjacentDuplicates(List<string> sources)
    {
        var result = new List<string>();
        string previous = null;
        foreach (var source in sources)
        {
            string identity = YoutubeId(source) ?? source;
            if (!String.Equals(identity, previous, StringComparison.Ordinal)) result.Add(source);
            previous = identity;
        }
        return result;
    }

    private int FindPlayedIndex(Dictionary<int, Track> played, string path, int index, bool backwards)
    {
        if (String.IsNullOrEmpty(path)) return -1;
        int closest = -1;
        foreach (var entry in played)
        {
            if (entry.Key == index || !String.Equals(entry.Value.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
            if (closest == -1 || Math.Abs(entry.Key - index) < Math.Abs(closest - index) ||
                (Math.Abs(entry.Key - index) == Math.Abs(closest - index) && (backwards ? entry.Key < closest : entry.Key > closest)))
                closest = entry.Key;
        }
        return closest;
    }

    private int WaitTrack(IntPtr window, int slot, int expectedCount, string path, int index, int count,
                          bool followed, Dictionary<int, Track> played, out int jumpTo)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        bool seen = followed, nearEnd = false, eqApplied = false;
        int previousElapsed = -1;
        jumpTo = -1;
        while (true)
        {
            CheckCancellation();
            var state = ReadPlayerStatus(window, 104, 0);
            var position = ReadPlayerStatus(window, 125, 0);
            var length = ReadPlayerStatus(window, 124, 0);
            if (seen && position != slot && !nearEnd && (state == 1 || state == 3) && position >= 0 && position < length)
            {
                jumpTo = FindPlayedIndex(played, ReadPlaylistPath(window, position), index, position < slot);
                if (jumpTo >= 0) return 4;
            }
            if (length != expectedCount && seen) return 2;
            if (seen && (position != slot || state == 0)) return nearEnd ? 0 : 2;
            if (position == slot && length == expectedCount && (state == 1 || state == 3))
            {
                seen = true;
                MarkHistoryPlayed();
                if (!eqApplied) { ApplyEqualizer(path); eqApplied = true; }
                var duration = ReadPlayerStatus(window, 105, 2);
                var elapsed = ReadPlayerStatus(window, 105, 0);
                if (PlaybackWrapped(nearEnd, previousElapsed, elapsed))
                {
                    if (!String.Equals(ReadPlaylistPath(window, slot), path, StringComparison.OrdinalIgnoreCase))
                        return 2;
                    SendPlayerMessage(window, 0x111, 40047, 0);
                    return 0;
                }
                previousElapsed = elapsed;
                nearEnd = duration > 0 && elapsed > 0 && duration - elapsed <= 1200;
            }
            if (seen)
            {
                jumpTo = Interlocked.Exchange(ref requestedIndex, -1);
                int command = Interlocked.Exchange(ref navigation, 0);
                if (jumpTo >= 0 && jumpTo < count) return 3;
                if ((command < 0 && index > 0) || (command > 0 && index + 1 < count)) return command;
            }
            if (!seen && DateTime.UtcNow >= deadline) return 2;
            Thread.Sleep(800);
        }
    }

    private void DeleteTemporaryTrack(IntPtr window, int slot, string path)
    {
        int count = ReadPlayer(window, 124, 0);
        if (slot >= count || !String.Equals(ReadPlaylistPath(window, slot), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Não consegui confirmar a entrada temporária no WACUP. Arquivo preservado: " + path);

        if (ReadPlayer(window, 125, 0) == slot && ReadPlayer(window, 104, 0) != 0)
            SendPlayerMessage(window, 0x111, 40047, 0); // Stop.
        var editor = SendPlayerMessage(window, 0x400, 1, 260); // IPC_GETWND, playlist editor.
        if (editor == IntPtr.Zero) throw new InvalidOperationException("Editor de playlist indisponível. Arquivo preservado: " + path);
        if (ReadPlayer(window, 124, 0) != count || !String.Equals(ReadPlaylistPath(window, slot), path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A playlist mudou durante a remoção. Arquivo preservado: " + path);

        SendWindow(editor, 0x400, 104, slot); // IPC_PE_DELETEINDEX.
        if (ReadPlayer(window, 124, 0) != count - 1)
            throw new InvalidOperationException("O WACUP não confirmou a remoção. Arquivo preservado: " + path);
        for (int i = 0; i < count - 1; i++)
        {
            var other = ReadPlaylistPath(window, i);
            if (other == null || String.Equals(other, path, StringComparison.OrdinalIgnoreCase))
            {
                log("O arquivo temporário foi mantido porque pode haver outra referência no WACUP.");
                return;
            }
        }
        File.Delete(path);
        log("Faixa temporária removida do WACUP.");
    }

    private string ReadPlaylistPath(IntPtr window, int slot)
    {
        window = CurrentPlayerWindow(window);
        IntPtr pointer = SendPlayerMessage(window, 0x400, slot, 214); // IPC_GETPLAYLISTFILEW.
        long raw = pointer.ToInt64();
        if (raw < 0 && raw >= Int32.MinValue) pointer = new IntPtr((long)unchecked((uint)raw));
        if (pointer.ToInt64() <= 1) return null;
        uint pid;
        GetWindowThreadProcessId(window, out pid);
        var process = OpenProcess(0x0010, false, pid); // PROCESS_VM_READ.
        if (process == IntPtr.Zero) return null;
        try
        {
            var buffer = new byte[2048];
            var text = new StringBuilder();
            for (int offset = 0; offset < 65536;)
            {
                var address = IntPtr.Add(pointer, offset);
                int length = Math.Min(buffer.Length, 4096 - (int)(address.ToInt64() & 4095));
                UIntPtr bytesRead;
                if (!ReadProcessMemory(process, address, buffer, (UIntPtr)length, out bytesRead)) return null;
                int read = (int)bytesRead.ToUInt64();
                if (read < 2) return null;
                for (int i = 0; i + 1 < read; i += 2)
                {
                    char letter = (char)(buffer[i] | (buffer[i + 1] << 8));
                    if (letter == 0) return text.ToString();
                    text.Append(letter);
                }
                offset += read;
            }
            return null;
        }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] data, UIntPtr size, out UIntPtr read);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    private delegate bool WindowCallback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);

    private static IntPtr FindWindow(int id)
    {
        IntPtr result = IntPtr.Zero;
        EnumWindows(delegate(IntPtr hwnd, IntPtr data) {
            uint process;
            GetWindowThreadProcessId(hwnd, out process);
            if (process != id) return true;
            var name = new StringBuilder(64);
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() != "Winamp v1.x") return true;
            result = hwnd;
            return false;
        }, IntPtr.Zero);
        return result;
    }

    private IntPtr CurrentPlayerWindow(IntPtr window)
    {
        return mainWindow == IntPtr.Zero ? window : mainWindow;
    }

    private IntPtr SendPlayerMessage(IntPtr window, uint message, int argument, int command)
    {
        return SendWindow(CurrentPlayerWindow(window), message, argument, command);
    }

    private int ReadPlayer(IntPtr window, int command, int argument)
    {
        return unchecked((int)SendPlayerMessage(window, 0x400, argument, command).ToInt64());
    }

    private int ReadPlayerStatus(IntPtr window, int command, int argument)
    {
        Exception lastError = null;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try { return ReadPlayer(window, command, argument); }
            catch (InvalidOperationException error)
            {
                lastError = error;
                if (attempt == 1)
                {
                    bool running;
                    var replacement = FindPlayerWindow(out running);
                    if (replacement != IntPtr.Zero) mainWindow = replacement;
                }
                if (attempt < 4) Thread.Sleep(250);
            }
        }
        throw new InvalidOperationException("O WACUP não respondeu a uma consulta IPC após 5 tentativas. " +
            (lastError == null ? "" : lastError.Message), lastError);
    }

    private static IntPtr SendWindow(IntPtr window, uint message, int argument, int command)
    {
        lock (ipcGate)
        {
            IntPtr result;
            if (SendMessageTimeout(window, message, (IntPtr)argument, (IntPtr)command, 2, 700, out result) == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                string operation = message == 0x400 ? DescribeIpc(command) : message == 0x111 ? "WM_COMMAND " + argument : "mensagem " + message;
                string reason = error == 0 ? "timeout ou janela do player substituída" :
                    "erro Win32 " + error + ": " + new System.ComponentModel.Win32Exception(error).Message;
                throw new InvalidOperationException("O WACUP não respondeu a " + operation + " (" + reason + ").");
            }
            return result;
        }
    }

    private static string DescribeIpc(int command)
    {
        switch (command)
        {
            case 101: return "IPC_DELETE (limpar playlist)";
            case 102: return "IPC_STARTPLAY (iniciar faixa)";
            case 104: return "IPC_ISPLAYING (estado)";
            case 105: return "IPC_GETOUTPUTTIME (posição da faixa)";
            case 106: return "IPC_JUMPTOTIME (buscar posição)";
            case 121: return "IPC_SETPLAYLISTPOS (selecionar faixa)";
            case 124: return "IPC_GETLISTLENGTH (tamanho da playlist)";
            case 125: return "IPC_GETLISTPOS (posição da playlist)";
            case 127: return "IPC_GETEQDATA (ler equalizador)";
            case 128: return "IPC_SETEQDATA (ajustar equalizador)";
            case 214: return "IPC_GETPLAYLISTFILEW (ler faixa selecionada)";
            case 260: return "IPC_GETWND (abrir editor da playlist)";
            default: return "IPC " + command;
        }
    }
}
