using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace StreamDream
{
    /// <summary>
    /// The few choices the app remembers between runs, kept in
    /// %LocalAppData%\StreamDream\settings.json. A missing or damaged file means defaults.
    /// </summary>
    public sealed class AppSettings
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StreamDream", "settings.json");

        public string? Theme { get; set; }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Couldn't read settings: {ex.Message}");
            }

            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Couldn't save settings: {ex.Message}");
            }
        }
    }
}
