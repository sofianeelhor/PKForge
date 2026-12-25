// Builds the BDSP-style icon add-on the app downloads as one archive, and prints its size and
// SHA-256 for SpritePackDownloader.
//
//   dotnet run --project tools/SpritePack -- <output-dir>

if (args is not [var output])
{
    Console.Error.WriteLine("usage: SpritePack <output-dir>");
    return 2;
}
return await BdspPack.BuildAsync(Path.GetFullPath(output));
