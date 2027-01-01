using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FDR.Tools.Library
{
    // Why a photo is Best
    internal enum BestType
    {
        [Display(Name = "the sharpest of its pose")]
        SharpestOfThePose,
        [Display(Name = "the sharpest of its pose in its usual light")]
        SharpestOfThePoseInItsLight,
        [Display(Name = "one of the sharpest of its movement, each of another pose")]
        OneOfTheSharpestOfTheMovement,
    }

    // A photo among the poses: its pose's number, its movement's if it's in one, and why it's Best if it is
    internal sealed record PhotoInPoses(int Pose, int? Movement, BestType? Best);

    // A movement: its photos in their order of time and how long it took
    internal sealed record Movement(int[] Photos, double Seconds);

    // Two photos by their places in the list, the first one's before the other's, and how alike they are by their colour averages
    internal sealed record AlikePair(int First, int Other, double Likeness);

    // The poses and the movements of a folder's photos, each photo's place among them, null for a photo not measured; and the pairs
    // that would be of one pose by their colour averages but aren't, as their heads are different
    internal sealed record PosesFound(PhotoInPoses?[] Photos, int PoseCount, List<Movement> Movements, IReadOnlyList<AlikePair> OtherHeads);

    // The poses without the model, by each colour's averages across and down the picture, as tried on 260802 (see docs/analysis.md),
    // the movements, and the best of each
    internal static class Poses
    {
        // A shot moving fast has at least this many others within a second, at least half of them of other poses; a run of them
        // with pauses up to 3 seconds is a movement if it lasts the shortest movement and has 8 shots a second of it
        private const int LeastNeighbours = 4;
        private const double NeighbourSeconds = 1;
        private const double LongestPauseSeconds = 3;
        internal const int LeastShotsASecond = 8;

        // The measured square of a shot joining a pose sits on the same spot as the first's, moved with the frame, within this
        // share of the width
        private const int SameSpotShare = 80;

        // The best of a pose has its usual light: its brightest tenth no more than this below the pose's median, and no more than
        // this share burnt out
        private const double DarkerAtMost = 25;
        private const double BurntAtMost = 0.15;

        // The averages are of every 8 columns and rows (see Measuring.Averages)
        private const int AveragedPixels = 8;

        // Two shots at least this alike have their heads compared, or as alike as the setting asks if that's less, so a changed
        // setting above it finds the results there
        private const double HeadsComparedFrom = 0.8;

        // The shots alike by the colour averages that can be of one pose, each pair once, and how alike they are: of the same size
        // and taken within the settings' time, with the AF place on the same spot
        internal static List<AlikePair> AlikePairs(IReadOnlyList<PhotoMeasures?> measures, IReadOnlyList<PhotoLevel?> levels, RateSettings settings, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(measures);
            ArgumentNullException.ThrowIfNull(levels);
            ArgumentNullException.ThrowIfNull(settings);
            int count = measures.Count;
            var profiles = new Profile?[count];
            Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, index =>
            {
                if (measures[index] is { } measure) profiles[index] = new Profile(measure, settings.Poses.FrameShiftPercent);
            });
            var window = TimeSpan.FromSeconds(settings.Poses.TimeWindowSeconds);
            double alikeFrom = Math.Min(HeadsComparedFrom, settings.Poses.LikenessPercent / 100.0);
            var alike = new List<AlikePair>[count];
            Parallel.For(0, count, new ParallelOptions { CancellationToken = token }, first =>
            {
                alike[first] = [];
                if (measures[first] is not { Taken: { } firstTaken } firstMeasures) return;
                for (int other = first + 1; other < count; other++)
                {
                    if (measures[other] is not { Taken: { } otherTaken } otherMeasures || (otherTaken - firstTaken).Duration() > window
                        || otherMeasures.Width != firstMeasures.Width || otherMeasures.Height != firstMeasures.Height) continue;
                    var (likeness, shiftAcross, shiftDown) = profiles[first]!.MatchedWith(profiles[other]!);
                    // One without a level by its sharpness is alike by the frame alone
                    if (likeness >= alikeFrom && (levels[first]?.IsBySharpness != true || levels[other]?.IsBySharpness != true
                        || OnTheSameSpot(firstMeasures, otherMeasures, shiftAcross * AveragedPixels, shiftDown * AveragedPixels))) alike[first].Add(new AlikePair(first, other, likeness));
                }
            });
            return alike.SelectMany(pairs => pairs).ToList();
        }

        // The pairs whose heads tell whether they're of one pose: not those with a shot of a movement, whose poses are by the colour
        // averages alone, as its surroundings change too and can be as important as the animal (the user), nor those with a shot that
        // has no head to compare
        internal static List<AlikePair> PairsToCompare(IReadOnlyList<PhotoMeasures?> measures, IReadOnlyList<PhotoLevel?> levels, RateSettings settings, IReadOnlyList<AlikePair> alike)
        {
            ArgumentNullException.ThrowIfNull(measures);
            ArgumentNullException.ThrowIfNull(levels);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(alike);
            var joining = alike.Where(pair => pair.Likeness >= settings.Poses.LikenessPercent / 100.0).ToList();
            var (_, movementOf) = MovementsIn(measures, NumbersOf(Gathered(measures, levels, joining), measures), settings);
            return alike.Where(pair => movementOf[pair.First] == null && movementOf[pair.Other] == null && levels[pair.First]?.HeadMissing != true && levels[pair.Other]?.HeadMissing != true).ToList();
        }

        // With the pairs of AlikePairs if they're known already, and, with the AI model, whether two shots' heads are different: then
        // they aren't of one pose, unless one is in a movement
        internal static PosesFound Find(IReadOnlyList<PhotoMeasures?> measures, IReadOnlyList<PhotoLevel?> levels, RateSettings settings, CancellationToken token,
            IReadOnlyList<AlikePair>? alike = null, Func<int, int, bool>? headsDiffer = null)
        {
            alike ??= AlikePairs(measures, levels, settings, token);
            int count = measures.Count;
            var joining = alike.Where(pair => pair.Likeness >= settings.Poses.LikenessPercent / 100.0).ToList();
            var poses = Gathered(measures, levels, joining);
            var poseOf = NumbersOf(poses, measures);
            var (movements, movementOf) = MovementsIn(measures, poseOf, settings);
            var poseByTheFrame = poseOf;
            var apart = headsDiffer == null ? [] : joining.Where(pair => movementOf[pair.First] == null && movementOf[pair.Other] == null && headsDiffer(pair.First, pair.Other)).ToHashSet();
            if (apart.Count > 0)
            {
                poses = Gathered(measures, levels, joining.Where(pair => !apart.Contains(pair)).ToList());
                poseOf = NumbersOf(poses, measures);
            }

            var best = new BestType?[count];
            foreach (var movement in movements)
            {
                var chosenPoses = new HashSet<int>();
                foreach (int photo in BySharpness(movement.Photos.Where(photo => levels[photo]?.VerySharp == true), measures))
                {
                    if (chosenPoses.Count == settings.Movements.BestPerMovement) break;
                    if (!chosenPoses.Add(poseByTheFrame[photo]!.Value)) continue;
                    best[photo] = BestType.OneOfTheSharpestOfTheMovement;
                }
            }
            foreach (var pose in poses)
            {
                var withLevel = pose.Where(photo => movementOf[photo] == null && levels[photo]?.IsBySharpness == true).ToList();
                if (withLevel.Count == 0) continue;
                var bySharpness = BySharpness(withLevel, measures).ToList();
                var lights = withLevel.Select(photo => measures[photo]!.JudgedLight).OfType<LightMeasure>().Select(light => light.BrightestTenth).Order().ToArray();
                int? usual = lights.Length == 0 ? null : bySharpness.FindIndex(photo => measures[photo]!.JudgedLight is { } light
                    && light.BrightestTenth >= Median(lights) - DarkerAtMost && light.BurntShare <= BurntAtMost) is >= 0 and var found ? found : null;
                int chosen = bySharpness[usual ?? 0];
                if (levels[chosen]!.VerySharp) best[chosen] = usual is > 0 ? BestType.SharpestOfThePoseInItsLight : BestType.SharpestOfThePose;
            }

            var photos = Enumerable.Range(0, count).Select(photo => poseOf[photo] is { } pose ? new PhotoInPoses(pose, movementOf[photo], best[photo]) : null).ToArray();
            return new PosesFound(photos, poses.Count, movements, [.. apart.Where(pair => poseByTheFrame[pair.First] == poseByTheFrame[pair.Other] && poseOf[pair.First] != poseOf[pair.Other]).OrderBy(pair => pair.First).ThenBy(pair => pair.Other)]);
        }

        // The sharpest shot founds a pose, which every shot alike it joins that isn't in one yet, then the sharpest one left the
        // next; numbered in the order of their first shot
        private static List<List<int>> Gathered(IReadOnlyList<PhotoMeasures?> measures, IReadOnlyList<PhotoLevel?> levels, IReadOnlyList<AlikePair> joining)
        {
            var alikeOf = joining.Concat(joining.Select(pair => new AlikePair(pair.Other, pair.First, pair.Likeness))).ToLookup(pair => pair.First, pair => pair.Other);
            var placed = new bool[measures.Count];
            var poses = new List<List<int>>();
            foreach (int founder in FoundersInOrder(measures, levels))
            {
                if (placed[founder]) continue;
                var pose = alikeOf[founder].Where(other => !placed[other]).Order().Prepend(founder).ToList();
                foreach (int photo in pose) placed[photo] = true;
                poses.Add(pose);
            }
            return poses.OrderBy(pose => pose.Min(photo => measures[photo]!.Taken ?? DateTime.MaxValue)).ThenBy(pose => pose.Min()).ToList();
        }

        // Each shot's pose by its number
        private static int?[] NumbersOf(List<List<int>> poses, IReadOnlyList<PhotoMeasures?> measures)
        {
            var poseOf = new int?[measures.Count];
            for (int number = 0; number < poses.Count; number++)
                foreach (int photo in poses[number]) poseOf[photo] = number + 1;
            return poseOf;
        }

        private static (List<Movement> Movements, int?[] MovementOf) MovementsIn(IReadOnlyList<PhotoMeasures?> measures, int?[] poseOf, RateSettings settings)
        {
            var movements = MovementsOf(measures, poseOf, settings.Movements.ShortestSeconds);
            var movementOf = new int?[measures.Count];
            for (int number = 0; number < movements.Count; number++)
                foreach (int photo in movements[number].Photos) movementOf[photo] = number + 1;
            return (movements, movementOf);
        }

        // How alike two shots are by their colour averages, and how far the other's frame is moved against the first's, in averages
        internal static (double Likeness, int ShiftAcross, int ShiftDown) Compared(PhotoMeasures first, PhotoMeasures other, int shiftPercent) =>
            new Profile(first, shiftPercent).MatchedWith(new Profile(other, shiftPercent));

        // The order the shots found the poses in: the sharpest first, the photos with a level by their sharpness before those without
        // one, and those without a sharpness value last, each in its order
        private static IEnumerable<int> FoundersInOrder(IReadOnlyList<PhotoMeasures?> measures, IReadOnlyList<PhotoLevel?> levels) =>
            Enumerable.Range(0, measures.Count).Where(photo => measures[photo] != null)
                .OrderBy(photo => levels[photo]?.IsBySharpness != true).ThenByDescending(photo => measures[photo]!.JudgedSteepness ?? -1).ThenBy(photo => photo);

        private static IEnumerable<int> BySharpness(IEnumerable<int> photos, IReadOnlyList<PhotoMeasures?> measures) =>
            photos.OrderByDescending(photo => measures[photo]!.JudgedSteepness ?? -1).ThenBy(photo => photo);

        private static double Median(double[] ordered) => ordered.Length % 2 == 1 ? ordered[ordered.Length / 2] : (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2;

        // Where the camera focused moved as the frame did: a shot of the same pose with the AF place elsewhere on the animal is
        // another moment
        private static bool OnTheSameSpot(PhotoMeasures first, PhotoMeasures other, int shiftAcross, int shiftDown) =>
            first.Sharpness is { } firstSquare && other.Sharpness is { } otherSquare
            && Math.Sqrt(Math.Pow(otherSquare.CentreX - firstSquare.CentreX - shiftAcross, 2) + Math.Pow(otherSquare.CentreY - firstSquare.CentreY - shiftDown, 2)) <= (double)first.Width / SameSpotShare;

        // The fast shots in their order of time, and the runs of them long enough and dense enough to be movements
        private static List<Movement> MovementsOf(IReadOnlyList<PhotoMeasures?> measures, int?[] poseOf, double shortestSeconds)
        {
            var timed = Enumerable.Range(0, measures.Count).Where(photo => measures[photo]?.Taken != null).OrderBy(photo => measures[photo]!.Taken).ThenBy(photo => photo).ToArray();
            double SecondsBetween(int first, int other) => (measures[other]!.Taken!.Value - measures[first]!.Taken!.Value).TotalSeconds;
            var fast = timed.Where(photo =>
            {
                var neighbours = timed.Where(other => other != photo && Math.Abs(SecondsBetween(photo, other)) <= NeighbourSeconds).ToList();
                return neighbours.Count >= LeastNeighbours && 2 * neighbours.Count(other => poseOf[other] != poseOf[photo]) >= neighbours.Count;
            }).ToList();

            var movements = new List<Movement>();
            var run = new List<int>();
            void Close()
            {
                double seconds = run.Count > 0 ? SecondsBetween(run[0], run[^1]) : 0;
                if (run.Count > 0 && seconds >= shortestSeconds && run.Count >= LeastShotsASecond * shortestSeconds) movements.Add(new Movement([.. run], seconds));
                run.Clear();
            }
            foreach (int photo in fast)
            {
                if (run.Count > 0 && SecondsBetween(run[^1], photo) > LongestPauseSeconds) Close();
                run.Add(photo);
            }
            Close();
            return movements;
        }

        // A shot's colour averages across and down, each colour's background's slow change taken off (minus its moving average,
        // an eighth of the width, a seventh of the height wide) and its mean, as compared with another shot's by sliding
        private sealed class Profile
        {
            private readonly double[][] across;
            private readonly double[][] down;
            // Squared, so the same shot again is exactly alike: the root of a square is the number again, a root squared not always
            private readonly double acrossSquared;
            private readonly double downSquared;
            private readonly int acrossShift;
            private readonly int downShift;

            internal Profile(PhotoMeasures measures, int shiftPercent)
            {
                across = measures.ColumnAverages.Select(colour => Centred(colour, Math.Max(1, colour.Length / 8))).ToArray();
                down = measures.RowAverages.Select(colour => Centred(colour, Math.Max(1, colour.Length / 7))).ToArray();
                acrossSquared = across.Sum(colour => Dot(colour, colour));
                downSquared = down.Sum(colour => Dot(colour, colour));
                acrossShift = across.Length > 0 ? across[0].Length * shiftPercent / 100 : 0;
                downShift = down.Length > 0 ? down[0].Length * shiftPercent / 100 : 0;
            }

            // How alike the two are, the lower of across and down, each the best match of the other's averages slid up to the
            // shift limit against this one's, and how far the other's are moved against these then, in averages
            internal (double Likeness, int ShiftAcross, int ShiftDown) MatchedWith(Profile other)
            {
                var (likenessAcross, shiftAcross) = Matched(across, acrossSquared, other.across, other.acrossSquared, acrossShift);
                var (likenessDown, shiftDown) = Matched(down, downSquared, other.down, other.downSquared, downShift);
                return (Math.Min(likenessAcross, likenessDown), shiftAcross, shiftDown);
            }

            // Every shift up to the limit tried; the match is divided by both whole curves' size. Two pictures without any change
            // that way can't be told apart by it.
            private static (double Likeness, int Shift) Matched(double[][] first, double firstSquared, double[][] other, double otherSquared, int largestShift)
            {
                if (firstSquared == 0 && otherSquared == 0) return (1, 0);
                if (firstSquared == 0 || otherSquared == 0) return (0, 0);
                int length = first[0].Length;
                double best = double.NegativeInfinity;
                int bestShift = 0;
                for (int shift = -largestShift; shift <= largestShift; shift++)
                {
                    int from = Math.Max(0, -shift), to = Math.Min(length, length - shift);
                    double sum = 0;
                    for (int colour = 0; colour < first.Length; colour++)
                        sum += Dot(first[colour].AsSpan(from, to - from), other[colour].AsSpan(from + shift, to - from));
                    if (sum > best)
                    {
                        best = sum;
                        bestShift = shift;
                    }
                }
                return (best / Math.Sqrt(firstSquared * otherSquared), bestShift);
            }

            // The averages minus their moving average, the curve's ends repeated beyond it, and minus their mean
            private static double[] Centred(int[] tenths, int window)
            {
                int length = tenths.Length;
                if (length == 0) return [];
                var sums = new double[length + 2 * window + 1];
                for (int at = 0; at < length + 2 * window; at++) sums[at + 1] = sums[at] + tenths[Math.Clamp(at - window, 0, length - 1)];
                var centred = new double[length];
                for (int at = 0; at < length; at++)
                {
                    int from = at - window / 2 + window;
                    centred[at] = tenths[at] - (sums[from + window] - sums[from]) / window;
                }
                double mean = centred.Average();
                for (int at = 0; at < length; at++) centred[at] -= mean;
                return centred;
            }

            private static double Dot(ReadOnlySpan<double> first, ReadOnlySpan<double> other)
            {
                var vectors = MemoryMarshal.Cast<double, Vector<double>>(first);
                var otherVectors = MemoryMarshal.Cast<double, Vector<double>>(other);
                var sum = Vector<double>.Zero;
                for (int at = 0; at < vectors.Length; at++) sum += vectors[at] * otherVectors[at];
                double total = Vector.Sum(sum);
                for (int at = vectors.Length * Vector<double>.Count; at < first.Length; at++) total += first[at] * other[at];
                return total;
            }
        }
    }
}
