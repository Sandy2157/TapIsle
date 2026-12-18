using System;
using System.Diagnostics;
using System.IO;

namespace TapIsle.Core
{
    internal static class ReceivedFolder
    {
        private static readonly object Gate = new object();
        private static string previous;
        private static long last;

        // Older clients have no batch marker. Coalesce a burst in the same directory.
        internal static bool ShouldReveal(string folder, long now)
        {
            lock (Gate) {
                bool show = !string.Equals(previous, folder, StringComparison.OrdinalIgnoreCase)
                    || now - last >= 3 * Stopwatch.Frequency;
                previous = folder;
                last = now;
                return show;
            }
        }

        internal static void Reveal(string path)
        {
            try {
                if (ShouldReveal(Path.GetDirectoryName(path), Stopwatch.GetTimestamp()))
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
            } catch (Exception ex) { Log.Warn(ex.Message); }
        }
    }
}
