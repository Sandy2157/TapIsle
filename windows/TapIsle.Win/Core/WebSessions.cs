using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace TapIsle.Core
{
    /// <summary>
    /// Short-lived session tokens for the embedded web console. The page must
    /// first exchange the desktop pairing code (or an existing token) for one of
    /// these; the loopback bridge and every HTTP endpoint require it.
    /// </summary>
    internal static class WebSessions
    {
        private struct Session { public DateTime Expires; public bool Paired; }
        private static readonly ConcurrentDictionary<string, Session> Tokens =
            new ConcurrentDictionary<string, Session>(StringComparer.Ordinal);
        private static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

        public static string Create(bool paired)
        {
            string token = NewToken();
            Tokens[token] = new Session {Expires=DateTime.UtcNow.Add(Lifetime), Paired=paired};
            return token;
        }

        public static bool IsValid(string token, bool requirePaired=false)
        {
            if (string.IsNullOrEmpty(token)) return false;
            Session session;
            if (!Tokens.TryGetValue(token, out session)) return false;
            if (session.Expires > DateTime.UtcNow) return !requirePaired || session.Paired;
            Session removed;
            Tokens.TryRemove(token, out removed);
            return false;
        }

        public static void Clear()
        {
            Tokens.Clear();
        }

        private static string NewToken()
        {
            byte[] bytes = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new System.Text.StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
