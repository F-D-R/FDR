namespace FDR.Tuning
{
    // Photos, and how many of them have their small copy
    public sealed record PhotoCount(int Photos, int WithCopy);

    // An earlier round's answers, or all of them; Given is by the answer
    public sealed record RoundTotals(int? Round, int Answers, PhotoCount Photos, IReadOnlyDictionary<SharpnessAnswer, int> Given);

    // What was taken over from before the tool, counted, to check it against what was expected; the copies are all samples'
    public sealed record SampleTotals(PhotoCount Photos, long CopiesLength, int MissingFiles, IReadOnlyList<(string Camera, PhotoCount Photos)> Cameras,
        IReadOnlyList<RoundTotals> SharpnessRounds, RoundTotals AllSharpness, PhotoCount Outlines, PhotoCount LearnedShots, int WithCameraEye, int LearnedDays)
    {
        // The files are the copies' and the pictures' names with their lengths
        public static SampleTotals Of(Samples samples, IReadOnlyDictionary<string, long> copies, IReadOnlyCollection<string> pictures)
        {
            PhotoCount CountOf(IEnumerable<string> ids)
            {
                var photos = ids.Distinct().Select(id => samples.Photos.GetValueOrDefault(id)).ToList();
                return new PhotoCount(photos.Count, photos.Count(photo => photo?.Copy != null));
            }
            RoundTotals RoundOf(int? round, IReadOnlyCollection<EarlierAnswer> answers) =>
                new(round, answers.Count, CountOf(answers.Select(answer => answer.Sample)), answers.GroupBy(answer => answer.Value.ToObject<SharpnessAnswer>()).ToDictionary(group => group.Key, group => group.Count()));

            var named = samples.Photos.Values.Select(photo => photo.Copy).OfType<string>().ToList();
            var takenOver = samples.Photos.Values.Where(photo => photo.Category != null).ToList();
            var sharpness = samples.EarlierAnswers.Where(answer => answer.Wizard == Wizard.Sharpness).ToList();
            return new SampleTotals(
                CountOf(takenOver.Select(photo => photo.Id)),
                named.Sum(copy => copies.GetValueOrDefault(copy)),
                named.Count(copy => !copies.ContainsKey(copy)) + samples.EarlierAnswers.Select(answer => answer.Picture).OfType<string>().Distinct().Count(picture => !pictures.Contains(picture)),
                takenOver.Where(photo => photo.Camera != null).GroupBy(photo => photo.Camera!).Select(group => (group.Key, CountOf(group.Select(photo => photo.Id)))).OrderByDescending(camera => camera.Item2.Photos).ToList(),
                sharpness.GroupBy(answer => answer.Round).OrderBy(group => group.Key).Select(group => RoundOf(group.Key, group.ToList())).ToList(),
                RoundOf(null, sharpness),
                CountOf(samples.EarlierAnswers.Where(answer => answer.Wizard == Wizard.Outline).Select(answer => answer.Sample)),
                new PhotoCount(samples.LearnedShots.Select(shot => shot.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(), CountOf(samples.LearnedShots.Select(shot => shot.Sample).OfType<string>()).WithCopy),
                samples.LearnedShots.Count(shot => shot.Eye != null),
                samples.LearnedShots.Select(shot => shot.Day).Distinct().Count());
        }
    }
}
