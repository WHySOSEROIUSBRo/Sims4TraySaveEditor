using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SocialTarget
    {
        public SocialSimReference Reference;
        public ulong HouseholdId, ZoneId;
        public string Name, Household, Lot, World, Status;
        public string HouseholdScope;
        public string ThumbnailPath, HouseholdThumbnailPath;
        public bool PortraitIsIndividual, CanEditFamily;
        public bool CanEditSocial = true;
        public ulong? Age;
        public ulong SpouseId, FianceId;
    }

    internal static class SocialPairs
    {
        internal static string SimKey(SocialSimReference sim)
        {
            if (sim.DraftMemberId != Guid.Empty) return "work:" + sim.DraftMemberId.ToString("N");
            return (sim.TrayFile ?? "") + ":" + sim.SimId.ToString("X16", CultureInfo.InvariantCulture);
        }

        internal static bool IsSameSim(SocialSimReference first, SocialSimReference second)
        {
            return first != null && second != null && first.DraftMemberId == second.DraftMemberId && first.SimId == second.SimId &&
                String.Equals(first.TrayFile, second.TrayFile, StringComparison.OrdinalIgnoreCase);
        }

        internal static string PairKey(SocialSimReference first, SocialSimReference second)
        {
            string left = SimKey(first), right = SimKey(second);
            return StringComparer.OrdinalIgnoreCase.Compare(left, right) <= 0 ? left + "|" + right : right + "|" + left;
        }

        internal static SocialSimReference Other(SocialRelationshipChange change, SocialSimReference sim)
        {
            if (IsSameSim(change.First, sim)) return change.Second;
            return IsSameSim(change.Second, sim) ? change.First : null;
        }
    }

    internal sealed class RelationshipPairState
    {
        internal float? SavedFriendship, SavedRomance;
        internal int Friendship, Romance;
        internal bool Dating, Changed, CanEdit, CanRomance, CanDate;
        internal IReadOnlyList<RelationshipMemoryCard> Memories;
    }

    internal sealed class RelationshipDraft
    {
        internal const ulong Crush = 272837;
        private readonly Dictionary<string, SocialRelationshipSnapshot> saved;
        private readonly Dictionary<string, EditorSaveChange> pending;
        private readonly bool canWrite;

        internal bool Changed { get; private set; }
        internal IEnumerable<EditorSaveChange> Pending { get { return pending.Values; } }

        internal RelationshipDraft(IEnumerable<SocialRelationshipSnapshot> relationships, IEnumerable<EditorSaveChange> queued, bool canWrite)
        {
            this.canWrite = canWrite;
            saved = relationships.GroupBy(item => SocialPairs.PairKey(new SocialSimReference { SimId = item.FirstId },
                new SocialSimReference { SimId = item.SecondId }), StringComparer.OrdinalIgnoreCase)
                .Where(pair => pair.Count() == 1).ToDictionary(pair => pair.Key, pair => pair.Single(), StringComparer.OrdinalIgnoreCase);
            pending = queued.Where(edit => edit.Social != null)
                .ToDictionary(edit => SocialPairs.PairKey(edit.Social.First, edit.Social.Second), StringComparer.OrdinalIgnoreCase);
        }

        internal RelationshipPairState Read(SocialTarget subject, SocialTarget target)
        {
            var result = new RelationshipPairState { Memories = new RelationshipMemoryCard[0] };
            if (subject == null || target == null || SocialPairs.IsSameSim(subject.Reference, target.Reference)) return result;
            string key = SocialPairs.PairKey(subject.Reference, target.Reference);
            SocialRelationshipSnapshot baseline;
            EditorSaveChange edit;
            saved.TryGetValue(key, out baseline);
            pending.TryGetValue(key, out edit);
            var change = edit == null ? null : edit.Social;
            result.SavedFriendship = baseline == null ? null : baseline.Friendship;
            result.SavedRomance = baseline == null ? null : baseline.Romance;
            result.Friendship = change != null && change.Friendship.HasValue ? change.Friendship.Value : Score(result.SavedFriendship);
            result.Romance = change != null && change.Romance.HasValue ? change.Romance.Value : Score(result.SavedRomance);
            result.Dating = change != null && change.Dating.HasValue ? change.Dating.Value : baseline != null && baseline.IsDating;
            result.Changed = edit != null;
            result.CanEdit = canWrite && subject.CanEditSocial && target.CanEditSocial;
            result.CanRomance = result.CanEdit && ((subject.Age == 8 && target.Age == 8) || (Adult(subject.Age) && Adult(target.Age)));
            result.CanDate = result.CanEdit && !ArePartners(subject, target) && (result.CanRomance || result.Dating);

            var memories = new List<RelationshipMemoryCard>();
            if (baseline != null) {
                bool aligned = baseline.FirstId == subject.Reference.SimId;
                memories.AddRange((aligned ? baseline.FirstSentiments : baseline.SecondSentiments).Select(id => new RelationshipMemoryCard(id, true, false)));
                memories.AddRange((aligned ? baseline.SecondSentiments : baseline.FirstSentiments).Select(id => new RelationshipMemoryCard(id, false, false)));
            }
            foreach (var memory in OrientedMemories(change, subject.Reference)) {
                memories.RemoveAll(item => item.Id == memory.Id && item.FromSubject == memory.FromFirst);
                if (memory.Add) memories.Add(new RelationshipMemoryCard(memory.Id, memory.FromFirst, true));
            }
            result.Memories = memories;
            return result;
        }

        internal void SetScores(SocialTarget subject, SocialTarget target, int? friendship, int? romance, bool? dating)
        {
            var state = Read(subject, target);
            if (!state.CanEdit) return;
            string key = SocialPairs.PairKey(subject.Reference, target.Reference);
            var change = Edit(key, subject, target);
            SocialRelationshipSnapshot baseline;
            saved.TryGetValue(key, out baseline);
            if (friendship.HasValue) change.Friendship = Difference(friendship.Value, state.SavedFriendship);
            if (state.CanRomance && romance.HasValue) change.Romance = Difference(romance.Value, state.SavedRomance);
            if (state.CanDate && dating.HasValue) change.Dating = dating.Value == (baseline != null && baseline.IsDating) ? null : dating;
            Store(key, change);
        }

        internal bool SetMemory(SocialTarget subject, SocialTarget target, ulong id, bool fromSubject, bool add)
        {
            var state = Read(subject, target);
            if (!state.CanEdit || SocialSentimentCatalog.Find(id) == null) return false;
            bool active = state.Memories.Any(item => item.Id == id && item.FromSubject == fromSubject);
            if (active == add) return true;
            if (add && state.Memories.Count(item => item.FromSubject == fromSubject) >= 4) return false;
            string key = SocialPairs.PairKey(subject.Reference, target.Reference);
            var change = Edit(key, subject, target);
            SocialRelationshipSnapshot baseline;
            saved.TryGetValue(key, out baseline);
            bool existed = baseline != null && ((baseline.FirstId == subject.Reference.SimId) == fromSubject ?
                baseline.FirstSentiments : baseline.SecondSentiments).Contains(id);
            var next = change.Sentiments.Where(item => item.Id != id || item.FromFirst != fromSubject).ToList();
            if (existed != add) next.Add(new SocialSentimentEdit { Id = id, FromFirst = fromSubject, Add = add });
            change.Sentiments = next.ToArray();
            Store(key, change);
            return true;
        }

        internal void Undo(SocialTarget subject, SocialTarget target)
        {
            if (Read(subject, target).CanEdit) Changed |= pending.Remove(SocialPairs.PairKey(subject.Reference, target.Reference));
        }

        private SocialRelationshipChange Edit(string key, SocialTarget subject, SocialTarget target)
        {
            EditorSaveChange edit;
            pending.TryGetValue(key, out edit);
            var old = edit == null ? null : edit.Social;
            return new SocialRelationshipChange { First = subject.Reference, Second = target.Reference,
                Friendship = old == null ? null : old.Friendship, Romance = old == null ? null : old.Romance,
                Dating = old == null ? null : old.Dating, Sentiments = OrientedMemories(old, subject.Reference).ToArray() };
        }

        private void Store(string key, SocialRelationshipChange change)
        {
            if (!change.Friendship.HasValue && !change.Romance.HasValue && !change.Dating.HasValue && change.Sentiments.Length == 0) {
                Changed |= pending.Remove(key);
                return;
            }
            pending[key] = new EditorSaveChange { Social = change };
            Changed = true;
        }

        private static IEnumerable<SocialSentimentEdit> OrientedMemories(SocialRelationshipChange change, SocialSimReference subject)
        {
            if (change == null || change.Sentiments == null) yield break;
            bool aligned = SocialPairs.IsSameSim(change.First, subject);
            foreach (var item in change.Sentiments)
                yield return new SocialSentimentEdit { Id = item.Id, Add = item.Add, FromFirst = item.FromFirst == aligned };
        }

        internal static bool ArePartners(SocialTarget first, SocialTarget second)
        {
            return String.Equals(first.Reference.TrayFile, second.Reference.TrayFile, StringComparison.OrdinalIgnoreCase) &&
                (first.SpouseId == second.Reference.SimId || first.FianceId == second.Reference.SimId ||
                    second.SpouseId == first.Reference.SimId || second.FianceId == first.Reference.SimId);
        }

        private static bool Adult(ulong? age) { return age == 16 || age == 32 || age == 64; }
        private static int Score(float? value)
        {
            return value.HasValue ? (int)Math.Round(Math.Max(-100, Math.Min(100, value.Value)), MidpointRounding.AwayFromZero) : 0;
        }
        private static int? Difference(int value, float? baseline) { return value == Score(baseline) ? (int?)null : value; }

        internal static string Describe(float? friendship, float? romance, bool isDating)
        {
            var states = new List<string>();
            if (isDating) states.Add(EditorLocale.Text("연인", "Dating"));
            if (friendship >= 60) states.Add(EditorLocale.Text("친한 친구", "Close friends"));
            else if (friendship >= 35) states.Add(EditorLocale.Text("친구", "Friends"));
            if (friendship.HasValue) states.Add(EditorLocale.Text("우정 ", "Friendship ") + friendship.Value.ToString("0.##", CultureInfo.CurrentCulture));
            if (romance.HasValue) states.Add(EditorLocale.Text("로맨스 ", "Romance ") + romance.Value.ToString("0.##", CultureInfo.CurrentCulture));
            return states.Count == 0 ? EditorLocale.Text("관계 없음", "No relationship") : String.Join(" · ", states);
        }
    }
}
