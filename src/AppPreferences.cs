using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class AppPreferences
{
    internal static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WACUPBaixarETocar", "Config.json");

    public string CookiesPath { get; set; }
    public string ModelPath { get; set; }
    public string DownloadFolder { get; set; }
    public int? PlaybackMode { get; set; }
    public bool AutomaticEq { get; set; }
    public string ThemeId { get; set; }

    internal static AppPreferences Load(string path)
    {
        if (!File.Exists(path)) return new AppPreferences();
        return new JavaScriptSerializer().Deserialize<AppPreferences>(File.ReadAllText(path)) ?? new AppPreferences();
    }

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string pending = path + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            File.WriteAllText(pending, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (!MoveFileEx(pending, path, 0x1 | 0x8))
                throw new IOException("Não foi possível salvar as preferências.", new System.ComponentModel.Win32Exception());
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileEx(string existing, string replacement, int flags);
}

