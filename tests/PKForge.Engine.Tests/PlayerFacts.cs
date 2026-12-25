using System.Security.Cryptography;
using System.Text;

namespace PKForge.Engine.Tests;

/// <summary>What a player's own save says about them, compared by its fingerprint: the saves and their owners stay out of the repository.</summary>
internal static class PlayerFacts
{
    public static string Of(params object?[] facts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', facts))))[..12];
}
