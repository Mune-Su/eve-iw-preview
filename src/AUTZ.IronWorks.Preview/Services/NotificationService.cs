// EVE-IW-Preview
// Copyright (C) 2026 Mune-Su
// SPDX-License-Identifier: GPL-3.0-only
// This program is free software, licensed under the GNU GPL version 3. It comes with NO WARRANTY. See the LICENSE file.
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Threading;

namespace AUTZ.IronWorks.Preview.Services;

/// <summary>Alert sounds and spoken alerts. (The border flash and the Windows notification are done by the manager and tray icon.)</summary>
internal sealed class NotificationService
{
    // Sounds play through Windows' MCI player (winmm): .wav, .mp3, .wma and, with the codecs Windows ships, .m4a / .aac.
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int mciSendString(string command, StringBuilder? result, int length, nint callback);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern bool PlaySound(byte[]? sound, nint module, uint flags);
    [DllImport("user32.dll")] private static extern bool MessageBeep(uint type);
    private const uint SND_ASYNC = 0x0001, SND_NODEFAULT = 0x0002, SND_MEMORY = 0x0004;
    private const uint MB_ICONEXCLAMATION = 0x30;

    private sealed class Playing
    {
        public string Alias = "";
        public DispatcherTimer Poll = null!;
        public DateTime Until;
    }

    private readonly List<Playing> _playing = new();
    private byte[]? _fallback;                       // kept alive while PlaySound reads it
    private object? _voice;
    private int _next;

    /// <summary>Plays a sound at 0–100% volume, for up to 10 s. If it can't play, the default sound plays and the reason is logged.</summary>
    public void Play(string id, int volume, string legacyFile = "")
    {
        if (id == SoundLibrary.NoneId) return;

        string? path;
        string what;
        if (id.Equals("Custom", StringComparison.OrdinalIgnoreCase) && File.Exists(legacyFile))
        {
            path = legacyFile;
            what = "old custom sound";
        }
        else
        {
            id = SoundLibrary.Normalise(id);
            path = SoundLibrary.PathOf(id);
            what = id.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) ? "custom sound" : id;
        }

        if (path is null)
        {
            Log.Write($"Alert sound not found ({what}). Played the default sound.");
            PlayDefault();
            return;
        }

        try
        {
            while (_playing.Count >= 6) Stop(_playing[0]);        // never pile up players

            string alias = "iwsound" + (++_next);
            int error = mciSendString($"open \"{path}\" type mpegvideo alias {alias}", null, 0, 0);
            if (error != 0)
            {
                Log.Write($"Alert sound couldn't play ({what}: MCI error {error}). Played the default sound.");
                PlayDefault();
                return;
            }
            mciSendString($"setaudio {alias} volume to {Math.Clamp(volume, 0, 100) * 10}", null, 0, 0);
            error = mciSendString($"play {alias}", null, 0, 0);
            if (error != 0)
            {
                mciSendString($"close {alias}", null, 0, 0);
                Log.Write($"Alert sound couldn't play ({what}: MCI error {error}). Played the default sound.");
                PlayDefault();
                return;
            }

            var item = new Playing { Alias = alias, Until = DateTime.UtcNow.AddSeconds(SoundLibrary.MaxSeconds) };
            item.Poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            item.Poll.Tick += (_, _) =>
            {
                // finished, or past the 10 s limit
                var mode = new StringBuilder(32);
                mciSendString($"status {alias} mode", mode, mode.Capacity, 0);
                if (DateTime.UtcNow >= item.Until || !mode.ToString().StartsWith("playing", StringComparison.OrdinalIgnoreCase)) Stop(item);
            };
            _playing.Add(item);
            item.Poll.Start();
            Log.Debug("ALERT", $"sound '{what}' at {Math.Clamp(volume, 0, 100)}%");
        }
        catch (Exception ex)
        {
            Log.Write($"Alert sound couldn't play ({what}: {ex.Message}). Played the default sound.");
            PlayDefault();
        }
    }

    private void Stop(Playing item)
    {
        _playing.Remove(item);
        try
        {
            item.Poll.Stop();
            mciSendString($"stop {item.Alias}", null, 0, 0);
            mciSendString($"close {item.Alias}", null, 0, 0);
        }
        catch { }
    }

    /// <summary>The built-in chime, played straight from the exe (works even where the media player is missing).</summary>
    private void PlayDefault()
    {
        try
        {
            using var stream = SoundLibrary.OpenBuiltIn("Chime");
            if (stream is null)
            {
                MessageBeep(MB_ICONEXCLAMATION);
                return;
            }
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _fallback = copy.ToArray();
            if (!PlaySound(_fallback, 0, SND_MEMORY | SND_ASYNC | SND_NODEFAULT)) MessageBeep(MB_ICONEXCLAMATION);
        }
        catch
        {
            MessageBeep(MB_ICONEXCLAMATION);
        }
    }

    /// <summary>Text-to-speech through Windows' built-in voice.</summary>
    public void Speak(string text)
    {
        try
        {
            if (_voice is null)
            {
                var type = Type.GetTypeFromProgID("SAPI.SpVoice");
                if (type is null) return;
                _voice = Activator.CreateInstance(type);
            }
            // 1 = speak in the background, 2 = cancel anything still being spoken
            ((dynamic)_voice!).Speak(text, 3);
        }
        catch (Exception ex)
        {
            Log.Write("Speech failed: " + ex.Message);
        }
    }
}

