using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class PlaylistHistory
{
    private static readonly object Gate = new object();
    private readonly string root;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };

    public sealed class Entry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public string Folder { get; set; }
        public int Mode { get; set; }
        public string PlaylistFile { get; set; }
        public DateTime? PlayedUtc { get; set; }
        public List<string> References { get; set; }
        public List<OwnedAudio> Downloads { get; set; }
    }

    public sealed class OwnedAudio
    {
        public string Path { get; set; }
        public long Length { get; set; }
        public long Stamp { get; set; }
    }

    internal PlaylistHistory(string folder = null)
    {
        root = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WACUPBaixarETocar", "Historico");
    }

    internal Entry Open(string id, string title, Uri url, string folder, int mode, string playlistFile)
    {
        lock (Gate)
        {
            var record = Read(RecordPath(id)) ?? new Entry {
                Id = id, Url = url.AbsoluteUri, Folder = folder, Mode = mode, PlaylistFile = playlistFile,
                References = new List<string>(), Downloads = new List<OwnedAudio>()
            };
            if (!String.IsNullOrWhiteSpace(title)) record.Title = title;
            if (String.IsNullOrWhiteSpace(record.Title)) record.Title = "Playlist do YouTube";
            return record;
        }
    }

    internal void RecordTrack(Entry entry, string file, bool created)
    {
        lock (Gate)
        {
            file = Path.GetFullPath(file);
            bool changed = !entry.References.Contains(file, StringComparer.OrdinalIgnoreCase);
            if (changed) entry.References.Add(file);
            if (created && !entry.Downloads.Any(track => SamePath(track.Path, file)))
            {
                var info = new FileInfo(file);
                entry.Downloads.Add(new OwnedAudio { Path = file, Length = info.Length, Stamp = info.LastWriteTimeUtc.Ticks });
                changed = true;
            }
            if (changed) Save(entry);
        }
    }

    internal void MarkPlayed(Entry entry)
    {
        lock (Gate)
        {
            entry.PlayedUtc = DateTime.UtcNow;
            Save(entry);
        }
    }

    internal Entry[] List()
    {
        lock (Gate)
            return ReadAll().Where(e => e.PlayedUtc.HasValue).OrderByDescending(e => e.PlayedUtc).ToArray();
    }

    internal int Remove(string id, bool deleteAudio)
    {
        lock (Gate)
        {
            var records = ReadAll().ToArray();
            var entry = records.SingleOrDefault(e => e.Id == id);
            if (entry == null) return 0;
            var shared = new HashSet<string>(records.Where(e => e.Id != id).SelectMany(e => e.References),
                StringComparer.OrdinalIgnoreCase);
            foreach (var other in records.Where(e => e.Id != id))
            {
                if (String.IsNullOrWhiteSpace(other.PlaylistFile) || !File.Exists(other.PlaylistFile)) continue;
                foreach (var line in File.ReadLines(other.PlaylistFile))
                    if (PathIsLocal(line)) shared.Add(Path.GetFullPath(line));
            }

            if (deleteAudio)
            {
                foreach (var folder in records.Select(r => r.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!PathIsLocal(folder) || !Directory.Exists(folder)) continue;
                    foreach (var playlist in Directory.EnumerateFiles(folder, "*.m3u8"))
                    {
                        if (SamePath(playlist, entry.PlaylistFile)) continue;
                        foreach (var line in File.ReadLines(playlist))
                        {
                            if (String.IsNullOrWhiteSpace(line) || line.StartsWith("#")) continue;
                            if (PathIsLocal(line)) shared.Add(Path.GetFullPath(line));
                            else if (!line.Contains("://") && !Path.IsPathRooted(line)) shared.Add(Path.GetFullPath(Path.Combine(folder, line)));
                        }
                    }
                }
            }

            int deleted = 0;
            if (deleteAudio)
            {
                foreach (var download in entry.Downloads)
                {
                    if (shared.Contains(download.Path) || !SafeOwnedFile(entry, download)) continue;
                    File.Delete(download.Path);
                    deleted++;
                }
            }
            if (IsGeneratedPlaylist(entry) && File.Exists(entry.PlaylistFile) && IsDirectFile(new FileInfo(entry.PlaylistFile)))
                File.Delete(entry.PlaylistFile);
            var queueFile = Path.Combine(Path.GetDirectoryName(root), "Filas", id + ".txt");
            if (File.Exists(queueFile)) File.Delete(queueFile);
            File.Delete(RecordPath(id));
            return deleted;
        }
    }

    private static bool SafeOwnedFile(Entry owner, OwnedAudio audio)
    {
        if (!PathIsLocal(audio.Path) || !String.Equals(Path.GetExtension(audio.Path), ".mp3", StringComparison.OrdinalIgnoreCase))
            return false;
        var parentFolder = Path.GetDirectoryName(Path.GetFullPath(audio.Path));
        var destination = Path.GetFullPath(owner.Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var temporaryFolder = Path.Combine(destination, "WACUP-Faixas-" + owner.Id.Substring(0, 16));
        if (!SamePath(parentFolder, destination) && !(owner.Mode == 3 && SamePath(parentFolder, temporaryFolder))) return false;
        var info = new FileInfo(audio.Path);
        if (!info.Exists || info.Length != audio.Length || info.LastWriteTimeUtc.Ticks != audio.Stamp) return false;
        return IsDirectFile(info);
    }

    private static bool IsDirectFile(FileInfo info)
    {
        for (var parent = info.Directory; parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return (info.Attributes & FileAttributes.ReparsePoint) == 0;
    }

    private static bool IsGeneratedPlaylist(Entry entry)
    {
        return PathIsLocal(entry.PlaylistFile) &&
            SamePath(Path.GetDirectoryName(entry.PlaylistFile), Path.GetFullPath(entry.Folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) &&
            Path.GetFileName(entry.PlaylistFile).StartsWith("Playlist-", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(entry.PlaylistFile).EndsWith("-" + entry.Id.Substring(0, 8) + ".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathIsLocal(string path)
    {
        return !String.IsNullOrEmpty(path) && path.Length > 2 && Char.IsLetter(path[0]) && path[1] == ':' &&
            (path[2] == '\\' || path[2] == '/');
    }

    private static bool SamePath(string a, string b)
    {
        return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    private IEnumerable<Entry> ReadAll()
    {
        if (!Directory.Exists(root)) yield break;
        foreach (string file in Directory.EnumerateFiles(root, "*.json"))
        {
            var entry = Read(file);
            if (entry != null) yield return entry;
        }
    }

    private Entry Read(string file)
    {
        if (!File.Exists(file)) return null;
        var entry = json.Deserialize<Entry>(File.ReadAllText(file));
        if (entry == null || entry.Id != Path.GetFileNameWithoutExtension(file) ||
            entry.References == null || entry.Downloads == null)
            throw new InvalidDataException("Uma entrada do histórico está inválida.");
        return entry;
    }

    private string RecordPath(string id)
    {
        if (String.IsNullOrEmpty(id) || id.Length != 64 || !id.All(Uri.IsHexDigit))
            throw new ArgumentException("Identificador de playlist inválido.");
        return Path.Combine(root, id + ".json");
    }

    private void Save(Entry entry)
    {
        Directory.CreateDirectory(root);
        string target = RecordPath(entry.Id);
        string pending = target + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllText(pending, json.Serialize(entry), new UTF8Encoding(false));
            if (!MoveFileEx(pending, target, 0x1 | 0x8))
                throw new IOException("Não foi possível salvar o histórico.", new System.ComponentModel.Win32Exception());
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existing, string replacement, int flags);
}
