using System.Net;
using System.Net.Sockets;

namespace GlurSolutions.Web.Security;

/// <summary>
/// Temporary lockout after repeated failed logins, per client address. There is no limit over everyone together, because
/// anybody could use that to lock the admin out; Cloudflare Access is what stops attacks from many addresses.
/// In memory only: it resets when the app restarts and is not shared between instances.
/// That is fine for a single App Service instance.
/// </summary>
public sealed class LoginThrottle
{
    public const int MaxAttempts = 5;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    private sealed class Entry
    {
        public int Attempts;
        public DateTime WindowStartUtc;
        public DateTime LockedUntilUtc;
    }

    private readonly Dictionary<string, Entry> _entries = new();
    private readonly object _gate = new();

    /// <summary>Counts a login attempt. Call it before checking the password, and Reset when the password was right.
    /// False when the client is locked out: do not check the password then.</summary>
    public bool TryAttempt(string client, out TimeSpan retryAfter)
    {
        var now = DateTime.UtcNow;
        var key = KeyFor(client);
        retryAfter = TimeSpan.Zero;
        lock (_gate)
        {
            Prune(now);
            if (!_entries.TryGetValue(key, out var e))
                _entries[key] = e = new Entry { WindowStartUtc = now };

            if (e.LockedUntilUtc > now)
            {
                retryAfter = e.LockedUntilUtc - now;
                return false;
            }

            if (++e.Attempts >= MaxAttempts)
            {
                // The last one: it is still checked, but the next one is not
                e.LockedUntilUtc = now + Lockout;
                e.Attempts = 0;
                e.WindowStartUtc = now;
            }
            return true;
        }
    }

    /// <summary>Clears this client's attempts after a successful login.</summary>
    public void Reset(string client)
    {
        lock (_gate) _entries.Remove(KeyFor(client));
    }

    // One IPv6 connection usually has a whole /64 network to pick addresses from, so the network counts as one client
    private static string KeyFor(string client)
    {
        if (!IPAddress.TryParse(client, out var ip)) return client;
        if (ip.IsIPv4MappedToIPv6) return ip.MapToIPv4().ToString();
        return ip.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(ip.GetAddressBytes(), 0, 8) : ip.ToString();
    }

    // Forgets clients that are not locked out and whose attempts are too old to count
    private void Prune(DateTime now)
    {
        var stale = _entries
            .Where(kv => kv.Value.LockedUntilUtc <= now && now - kv.Value.WindowStartUtc > Window)
            .Select(kv => kv.Key).ToList();
        foreach (var key in stale) _entries.Remove(key);
    }
}
