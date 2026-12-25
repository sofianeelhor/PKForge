using System.Security.Cryptography;
using System.Text;

namespace PKForge.Domain;

/// <summary>The parts of a resident's id ("save:DOCUMENT:box:slot:print").</summary>
public static class ParkIds
{
    /// <summary>
    /// The save a resident came from, short enough for an id. What players keep in the park is stored
    /// under it: another value would lose every resident of every save.
    /// </summary>
    public static string DocumentKey(string documentId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(documentId)))[..16];
}
