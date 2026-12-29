using FDR.Tools.Library;

namespace FDR.Tuning
{
    // A photo of the library, and the folder of photos it's in
    internal sealed record LibraryCandidate(string Folder, LibraryPhoto Photo)
    {
        // With the RAW folder in the folder, as the samples are written
        public string FolderOfFile => Photo.Name.LastIndexOf('/') is >= 0 and var end ? $"{Folder}/{Photo.Name[..end]}" : Folder;

        public string FileName => Photo.Name[(Photo.Name.LastIndexOf('/') + 1)..];

        public DateOnly? Day => Photo.Taken is { } taken ? DateOnly.FromDateTime(taken) : LibraryFolder.DayOf(Folder);

        public string PathOnThisComputer(AppConfig configurations) => Path.GetFullPath(Path.Combine(configurations.FillInVariables(FolderOfFile), FileName));
    }
}
