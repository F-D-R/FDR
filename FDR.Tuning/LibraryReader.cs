using FDR.Tools.Library;

namespace FDR.Tuning
{
    // Reads the RAWs of the photo library's file. Only the web and the program write into it, so one of an earlier version isn't converted here either.
    internal static class LibraryReader
    {
        // Null if there's no library yet
        public static PhotoLibrary? Read(string libraryPath, AppConfig configurations, GroupKeywords groupKeywords) => LibraryDatabase.ReadAsItIs(libraryPath, database =>
        {
            CheckVersion(database, libraryPath);
            var libraryFolders = new LibraryFolders(configurations);
            // One whose variable has no value on this computer is left out, as its photos can't be opened
            var roots = database.Roots().Select(root => (root.ID, libraryFolders.FolderOf(root).Path)).Where(root => root.Path != null).ToDictionary(root => root.ID, root => WrittenOf(configurations, root.Path!));
            var jpgAndRawFolders = JpgAndRawFolders.Of(configurations);
            var languages = database.Languages().Where(language => !language.IsDeleted).ToList();
            var animalLines = AnimalKinds.LinesFor(database.Keywords(), languages, groupKeywords.Animals);
            var groups = database.PicturesWithKeywords(languages).ToDictionary(picture => picture.PictureID, picture =>
            {
                var group = groupKeywords.GroupOf(picture.Keywords);
                return (Group: group, Kinds: group == PhotoGroup.Animals ? AnimalKinds.KindsOf(animalLines, languages, GroupKeywords.In(picture.Keywords)) : []);
            });
            var content = new LibraryContent(database);
            var photos = new Dictionary<string, List<LibraryPhoto>>(PhotoLibrary.FolderComparer);
            foreach (var picture in content.Pictures)
            {
                var (group, kinds) = groups.GetValueOrDefault(picture.ID, (null, []));
                var files = LibraryContent.BestFirst(content.FilesOf(picture.ID).Where(file => file.MissingSince == null && roots.ContainsKey(file.RootID))).ToList();
                var jpg = files.FirstOrDefault(file => Raw.IsJpg(file.Name));
                foreach (var (number, raw) in files.Where(file => RawContent.CanRead(file.Name)).Index())
                {
                    var folder = jpgAndRawFolders.PhotoFolderOf(new PictureFolder(roots[raw.RootID], raw.Folder)).Path;
                    var written = PathOf(roots[raw.RootID], folder);
                    if (!photos.TryGetValue(written, out var ofFolder)) photos.Add(written, ofFolder = []);
                    // The JPG goes with one of them only, as a CR2 and a DNG made of it are one photo
                    ofFolder.Add(PhotoOf(picture.Info, raw, PathOf(raw.Folder[folder.Length..].TrimStart('/'), raw.Name), number > 0 || jpg == null ? null : PathOf(PathOf(roots[jpg.RootID], jpg.Folder), jpg.Name)) with { PictureID = picture.ID, Group = group, Kinds = kinds });
                }
            }
            return new PhotoLibrary(photos.Select(folder => new LibraryFolder(folder.Key, folder.Value))) { AnimalLines = animalLines };
        });

        // Before anything else reads it, as that would convert it
        public static void CheckVersion(string libraryPath) => LibraryDatabase.ReadAsItIs(libraryPath, database =>
        {
            CheckVersion(database, libraryPath);
            return true;
        });

        private static void CheckVersion(LibraryDatabase database, string libraryPath)
        {
            if (database.IsOfAnEarlierVersion) throw new InvalidDataException($"The photo library {libraryPath} was made by an earlier version: open its page in the web first, which brings it up to date.");
        }

        // The folders added to the library, with their variables
        public static IReadOnlyList<string> FoldersOf(string libraryPath) => LibraryDatabase.ReadAsItIs(libraryPath, database => database.Roots().Select(root => root.Path).ToList()) ?? [];

        // As the samples' folders are
        internal static string WrittenOf(AppConfig configurations, string path) => configurations.FolderWrittenWithVariable(path, null).Replace(Path.DirectorySeparatorChar, '/');

        private static string PathOf(string folder, string name) => folder.Length == 0 ? name : name.Length == 0 ? folder : $"{folder.TrimEnd('/')}/{name}";

        // The library has the sizes as the photos are shown
        private static LibraryPhoto PhotoOf(PhotoInfo info, LibraryFile raw, string name, string? jpg)
        {
            var (width, height) = raw.Orientation >= 5 ? (raw.Height, raw.Width) : (raw.Width, raw.Height);
            return new LibraryPhoto(name, jpg, raw.Captured ?? info.Captured, info.Camera, info.Lens, width, height, raw.Orientation, info.Iso, info.Aperture, info.ShutterSpeed, info.FocalLength, raw.Error)
            {
                IsTurnedInItsJpg = raw.Width != raw.Height && raw.Width == info.Height && raw.Height == info.Width
            };
        }
    }
}
