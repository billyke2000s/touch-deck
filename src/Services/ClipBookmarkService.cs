using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using TouchDeck.Core;

namespace TouchDeck.Services
{
    public static class ClipBookmarkService
    {
        public static async Task<string> SaveAsync(ObsClient obs, bool screenshot)
        {
            var pressedAt = DateTimeOffset.Now;
            var folder = Path.Combine(ConfigStore.Folder, "ClipBookmarks");
            string? scene = obs.Connected && !string.IsNullOrWhiteSpace(obs.CurrentScene) ? obs.CurrentScene : null;
            // Query OBS only when pressed. No polling, recording or replay buffer.
            var stream = obs.Request("GetStreamStatus");
            var recording = obs.Request("GetRecordStatus");
            var image = screenshot && scene != null
                ? CaptureAsync(obs, scene, folder, pressedAt)
                : Task.FromResult<string?>(null);
            await Task.WhenAll(stream, recording, image);
            var streamTime = ClipBookmarkLog.ActiveTimecode(await stream);
            var recordingTime = ClipBookmarkLog.ActiveTimecode(await recording);
            var filename = await image;
            await ClipBookmarkLog.AppendAsync(folder, new ClipBookmarkEntry(pressedAt,
                streamTime, recordingTime, scene, filename));
            var time = streamTime ?? recordingTime ?? pressedAt.ToString("HH:mm:ss");
            return screenshot && filename == null
                ? $"Bookmark saved {time} (no screenshot)"
                : $"Bookmark saved {time}";
        }

        static async Task<string?> CaptureAsync(ObsClient obs, string scene, string folder, DateTimeOffset pressedAt)
        {
            try
            {
                var response = await obs.Request("GetSourceScreenshot", new JsonObject
                {
                    ["sourceName"] = scene, ["imageFormat"] = "jpg",
                    ["imageWidth"] = 960, ["imageCompressionQuality"] = 75,
                });
                var data = response?["imageData"]?.GetValue<string>();
                if (string.IsNullOrEmpty(data)) return null;
                var filename = $"{pressedAt:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.jpg";
                // Decode and write a single frame away from the UI thread.
                await Task.Run(async () =>
                {
                    Directory.CreateDirectory(folder);
                    await File.WriteAllBytesAsync(Path.Combine(folder, filename),
                        Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]));
                });
                return filename;
            }
            catch { return null; } // The timestamp still gets saved if the optional image fails.
        }
    }
}
