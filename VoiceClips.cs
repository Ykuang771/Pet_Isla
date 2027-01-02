using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Media;

namespace IslaDesktop
{
    internal sealed class VoiceClips : IDisposable
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslaDesktop", "voice");
        private MediaPlayer player;
        private readonly Random random = new Random();
        private string previous;

        internal static string[] Find(string folder, string kind)
        {
            if (!Directory.Exists(folder)) return new string[0];
            return Directory.GetFiles(folder).Where(file =>
            {
                string ext = Path.GetExtension(file), name = Path.GetFileNameWithoutExtension(file);
                return (ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) || ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)) &&
                    (name.Equals(kind, StringComparison.OrdinalIgnoreCase) || name.StartsWith(kind + "-", StringComparison.OrdinalIgnoreCase));
            }).ToArray();
        }

        public void Play(string kind)
        {
            try
            {
                var clips = Find(Folder, kind);
                if (clips.Length == 0) return;
                if (clips.Length > 1) clips = clips.Where(clip => clip != previous).ToArray();
                previous = clips[random.Next(clips.Length)];
                if (player == null) player = new MediaPlayer();
                player.Close();
                player.Open(new Uri(previous, UriKind.Absolute));
                player.Play();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
        }

        public void OpenFolder()
        {
            Directory.CreateDirectory(Folder);
            Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true });
        }

        public void Stop() { if (player != null) player.Close(); }
        public void Dispose() { if (player != null) player.Close(); }
    }
}
