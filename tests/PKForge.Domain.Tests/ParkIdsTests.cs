using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class ParkIdsTests
{
    /// <summary>Players' residents are stored under these very values.</summary>
    [Theory]
    [InlineData("content://com.example.documents/tree/primary%3ARoms/document/primary%3ARoms%2Fsaves%2Fpearl.sav", "D854DD4323956B51")]
    [InlineData("/storage/emulated/0/Pokémon Émeraude.srm", "524D5EE9617196E4")]
    [InlineData("", "E3B0C44298FC1C14")]
    public void A_save_keeps_the_key_its_residents_are_stored_under(string documentId, string key) =>
        Assert.Equal(key, ParkIds.DocumentKey(documentId));
}
