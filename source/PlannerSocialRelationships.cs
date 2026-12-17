using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private Task<IReadOnlyList<SocialRelationshipSnapshot>> socialRead;
        private Task<IReadOnlyList<FamilyRelationshipSnapshot>> genealogyRead;
        private IReadOnlyList<SocialRelationshipSnapshot> savedSocial = new SocialRelationshipSnapshot[0];

        private async void ReadSocialForWorkspace(SaveSnapshot source)
        {
            savedSocial = new SocialRelationshipSnapshot[0];
            var read = Task.Run(() => EditorSaveWriter.ReadSocialRelationships(source.Path, source.Fingerprint));
            socialRead = read;
            genealogyRead = Task.Run(() => EditorSaveWriter.ReadFamilyRelationships(source.Path, source.Fingerprint));
            try {
                var known = await read;
                if (IsDisposed || snapshot != source) return;
                savedSocial = known;
                if (familyWorkspace.Visible && !familyWorkspace.InlineGenealogyVisible)
                    familyWorkspace.SetDetail(BuildWorkspaceDetail(workspaceFamilyKey));
            }
            catch (Exception) { }
        }

        private Task OpenLotRelationshipEditor() { return OpenLotRelationshipTool(false); }
        private Task OpenLotGenealogyEditor() { return OpenLotRelationshipTool(true); }

        private async Task OpenLotRelationshipTool(bool fullGenealogy)
        {
            var subject = SelectedToolSubject();
            if (subject == null) return;
            var read = socialRead;
            var treeRead = genealogyRead;
            bool ready = read != null, treeReady = treeRead != null;
            IReadOnlyList<SocialRelationshipSnapshot> baseline = new SocialRelationshipSnapshot[0];
            IReadOnlyList<FamilyRelationshipSnapshot> familyBaseline = new FamilyRelationshipSnapshot[0];
            bool wait = (ready && !read.IsCompleted) || (treeReady && !treeRead.IsCompleted);
            if (wait) SetBusy(true, L("입주 가구의 관계를 읽는 중입니다.", "Reading residents’ relationships."));
            try {
                if (ready) {
                    try { baseline = await read; }
                    catch (Exception) { ready = false; }
                }
                if (treeReady) {
                    try { familyBaseline = await treeRead; }
                    catch (Exception) { treeReady = false; }
                }
            }
            finally { if (wait && !IsDisposed) SetBusy(false, null); }
            if (!IsCurrentToolSubject(subject) || activeLotTool != null) return;
            var directory = PlacedSocialSims(true).ToList();
            var localEdits = PendingToolEdits(subject);
            string trayFile = subject.IsTray ? subject.Reservation.TrayFile : null;
            string familyName = subject.IsTray ? subject.Reservation.DisplayName : ScheduledHouseholdName(subject.Family);
            var actors = new List<SocialTarget>();
            var excluded = RemovedWorkspaceMembers(subject.IsTray ? null : subject.Family, subject.Reservation);
            foreach (var sim in subject.Family.Roster.Where(item => item.Id != 0 && !excluded.Contains(item.Id))) {
                var reference = new SocialSimReference { SimId = sim.Id, TrayFile = trayFile };
                var listed = directory.FirstOrDefault(item => SocialPairs.IsSameSim(item.Reference, reference));
                if (listed == null) {
                    listed = SocialTargetFor(sim, trayFile, familyName, subject.Lot, subject.IsTray, localEdits);
                    listed.CanEditSocial = false;
                    listed.CanEditFamily = false;
                }
                actors.Add(listed);
            }
            actors.AddRange(directory.Where(item => item.ZoneId == subject.Lot.ZoneId && item.Reference.DraftMemberId != Guid.Empty));
            var social = new RelationshipDraft(baseline, EditQueue(), CompatibleSave && ready);
            var family = new RelationshipGenealogy(PlacedFamilyLinks(familyBaseline), EditQueue());
            if (fullGenealogy) {
                var editor = new GenealogyWorkspace(familyName + " · " + EditorLocale.Lot(subject.Lot), actors, directory,
                    social, family, CompatibleSave && treeReady, CaptureRelationshipMap);
                editor.Cancelled += CloseLotTool;
                editor.Applied += async () => {
                    if (!family.Changed) { CloseLotTool(); return; }
                    await CommitLotTool(subject, Enumerable.Empty<EditorSaveChange>(), null, null, family.Pending.ToArray());
                };
                PresentLotTool(editor);
                editor.AnimateOpen();
                return;
            }
            var workspace = new RelationshipWorkspace(familyName + " · " + EditorLocale.Lot(subject.Lot), actors, directory,
                social, family, CompatibleSave && treeReady, CaptureRelationshipMap);
            workspace.Cancelled += CloseLotTool;
            workspace.Applied += async () => {
                if (!social.Changed && !family.Changed) { CloseLotTool(); return; }
                await CommitLotTool(subject, Enumerable.Empty<EditorSaveChange>(), null,
                    social.Changed ? social.Pending.ToArray() : null, family.Changed ? family.Pending.ToArray() : null);
            };
            PresentLotTool(workspace);
            workspace.AnimateOpen();
        }

        private System.Drawing.Bitmap CaptureRelationshipMap()
        {
            var frame = map.CaptureFrame(true);
            if (frame == null) return null;
            try {
                using (var graphics = System.Drawing.Graphics.FromImage(frame)) {
                    foreach (var item in stage.Controls.Cast<Control>().Where(item => item.Visible)) {
                        Action<System.Drawing.Graphics> draw = ChromeDrawer(item);
                        if (draw == null) continue;
                        var state = graphics.Save();
                        graphics.TranslateTransform(item.Left - map.Left, item.Top - map.Top);
                        draw(graphics);
                        graphics.Restore(state);
                    }
                }
                return frame;
            }
            catch {
                frame.Dispose();
                throw;
            }
        }

        private IEnumerable<FamilyRelationshipChange> PlacedFamilyLinks(IEnumerable<FamilyRelationshipSnapshot> baseline, TrayFamily extraFamily = null)
        {
            foreach (var link in baseline)
                yield return new FamilyRelationshipChange { First = new SocialSimReference { SimId = link.FirstId },
                    Second = new SocialSimReference { SimId = link.SecondId }, Operation = link.Operation,
                    Maternal = link.Maternal, IsDerived = link.IsDerived };
            var sources = Queue().Select(TraySource).Concat(new[] { extraFamily }).Where(source => source != null).Distinct();
            foreach (var source in sources) {
                var reservation = Queue().FirstOrDefault(placement => TraySource(placement) == source);
                var removed = RemovedWorkspaceMembers(null, reservation);
                var directlyIncluded = new HashSet<ulong>(source.Sims.Select(sim => sim.Id).Where(id => !removed.Contains(id)));
                foreach (var sim in source.Sims.Where(sim => directlyIncluded.Contains(sim.Id))) {
                    foreach (var edge in sim.FamilyRelations.Where(item => directlyIncluded.Contains(item.TargetSimId) &&
                        (item.TypeCode == 0 || item.TypeCode == 1 || item.TypeCode == 7)))
                        yield return TrayFamilyLink(source.FileName, sim.Id, edge.TargetSimId, SimRelationEdit.AddParent);
                    if (sim.SignificantOtherId != 0 && sim.Id != sim.SignificantOtherId && directlyIncluded.Contains(sim.SignificantOtherId))
                        yield return TrayFamilyLink(source.FileName, sim.Id, sim.SignificantOtherId, SimRelationEdit.AddSpouse);
                }
            }
        }

        private static FamilyRelationshipChange TrayFamilyLink(string trayFile, ulong first, ulong second, SimRelationEdit operation)
        {
            return new FamilyRelationshipChange { First = new SocialSimReference { SimId = first, TrayFile = trayFile },
                Second = new SocialSimReference { SimId = second, TrayFile = trayFile }, Operation = operation };
        }

        private IEnumerable<SocialTarget> PlacedSocialSims(bool includePortraits = false)
        {
            if (snapshot == null) yield break;
            foreach (var lot in snapshot.Lots) {
                var occupancy = ProjectOccupancy(lot);
                var resident = occupancy.Household;
                var trayFamily = occupancy.Tray;
                if (resident == null && trayFamily == null) continue;
                var memberEdits = resident != null ? HouseholdEdits(resident).ToArray() :
                    occupancy.Reservation.MemberEdits ?? new EditorSaveChange[0];
                var portraits = !includePortraits ? null :
                    resident != null ? ResidentSimPortraits(resident) : trayFamily.SimThumbnailPaths;
                string householdPhoto = includePortraits ? ProjectedPhoto(occupancy) : null;
                var roster = resident != null ? resident.Roster : trayFamily.Sims;
                var removed = RemovedWorkspaceMembers(resident, occupancy.Reservation);
                foreach (var sim in roster.Where(item => item.Id != 0 && !removed.Contains(item.Id))) {
                    var row = SocialTargetFor(sim, resident != null ? null : trayFamily.FileName, occupancy.Name, lot,
                        occupancy.IsMoving, memberEdits);
                    row.HouseholdId = resident != null ? resident.Id : 0;
                    row.HouseholdScope = resident != null ? ResidentKey(resident) : TrayKey(trayFamily);
                    if (includePortraits) ApplyPortrait(row, portraits, householdPhoto);
                    yield return row;
                }
                foreach (var addition in MemberAdditions(resident, trayFamily))
                {
                    var row = AddedSocialTarget(addition, resident, trayFamily, occupancy.Name, lot, includePortraits, householdPhoto);
                    if (row != null) yield return row;
                }
            }
        }

        private static void ApplyPortrait(SocialTarget target, IDictionary<ulong, string> portraits, string fallback)
        {
            target.HouseholdThumbnailPath = fallback;
            string path;
            if (portraits != null && portraits.TryGetValue(target.Reference.SimId, out path)) {
                target.ThumbnailPath = path;
                target.PortraitIsIndividual = true;
            }
            else target.ThumbnailPath = fallback;
        }

        private static bool CanListSocialSim(SavedSim sim)
        {
            return sim.Id != 0 && (sim.SpeciesCode ?? 0) <= 1 && !sim.IsDeceased;
        }

        private static SocialTarget SocialTargetFor(SavedSim sim, string trayFile, string family, LotEntry lot,
            bool incoming, IEnumerable<EditorSaveChange> memberEdits)
        {
            var rename = memberEdits.LastOrDefault(edit => edit.SimId == sim.Id && (edit.FirstName != null || edit.LastName != null));
            string name = rename == null ? sim.Name : ((rename.FirstName ?? sim.FirstName) + " " + (rename.LastName ?? sim.LastName)).Trim();
            return new SocialTarget { Reference = new SocialSimReference { SimId = sim.Id, TrayFile = trayFile }, Age = sim.AgeFlags,
                SpouseId = sim.SignificantOtherId, FianceId = sim.FianceId,
                HouseholdId = sim.HouseholdId, ZoneId = lot.ZoneId, CanEditSocial = CanListSocialSim(sim),
                CanEditFamily = CanListSocialSim(sim),
                Name = name, Household = family, World = EditorLocale.World(EditorLocale.WorldKey(lot)), Lot = EditorLocale.Lot(lot),
                Status = incoming ? L("입주 예정", "Move-in queued") : L("거주 중", "Resident") };
        }

        private int RemoveUnplacedSocialEdits()
        {
            var edits = EditQueue();
            if (!edits.Any(edit => edit.Social != null || edit.FamilyRelation != null || edit.SimState != null)) return 0;
            var placed = new HashSet<string>(PlacedSocialSims().Select(sim => SocialPairs.SimKey(sim.Reference)), StringComparer.OrdinalIgnoreCase);
            var paused = DormantMemberEdits(edits, Queue(), false);
            paused.UnionWith(SuspendRemovedMemberRelations(edits, Queue()));
            var obsolete = edits.Where(edit => !paused.Contains(edit) && WorkEndpoints(edit).Any(sim =>
                !placed.Contains(SocialPairs.SimKey(sim)))).ToList();
            var groups = new HashSet<Guid>(obsolete.Where(edit => edit.FamilyRelation != null && edit.FamilyRelation.GroupId != Guid.Empty)
                .Select(edit => edit.FamilyRelation.GroupId));
            return edits.RemoveAll(edit => obsolete.Contains(edit) || (edit.FamilyRelation != null && groups.Contains(edit.FamilyRelation.GroupId)));
        }

        private static string SocialRemovalNotice(int count)
        {
            return count == 0 ? String.Empty : LF(" · 입주 대상에서 빠진 심의 편집 {0}건도 취소했습니다.",
                " · Cancelled {0} edits involving Sims without a home reservation.", count);
        }

        private IEnumerable<string> SocialOverview(SocialSimReference subject, IList<SocialTarget> directory, IList<EditorSaveChange> edits)
        {
            if (subject.SimId == 0 && subject.DraftMemberId == Guid.Empty) yield break;
            var pending = edits.Where(edit => edit.Social != null && SocialPairs.Other(edit.Social, subject) != null)
                .ToDictionary(edit => SocialPairs.PairKey(edit.Social.First, edit.Social.Second), edit => edit.Social, StringComparer.OrdinalIgnoreCase);
            if (subject.TrayFile == null)
                foreach (var relation in savedSocial.Where(item => item.FirstId == subject.SimId || item.SecondId == subject.SimId)) {
                    if (!relation.IsDating && !relation.Friendship.HasValue && !relation.Romance.HasValue) continue;
                    var other = new SocialSimReference { SimId = relation.FirstId == subject.SimId ? relation.SecondId : relation.FirstId };
                    var sim = snapshot.FindSim(other.SimId);
                    if (sim == null) continue;
                    var target = directory.FirstOrDefault(item => SocialPairs.IsSameSim(item.Reference, other));
                    var name = target == null ? sim.Name : target.Name;
                    string pair = SocialPairs.PairKey(other, subject);
                    SocialRelationshipChange change;
                    if (pending.TryGetValue(pair, out change)) {
                        pending.Remove(pair);
                        yield return name + " · " + RelationshipDraft.Describe(change.Friendship ?? relation.Friendship,
                            change.Romance ?? relation.Romance, change.Dating ?? relation.IsDating) + L(" · 변경 예약", " · Edit queued");
                    }
                    else yield return name + " · " + RelationshipDraft.Describe(relation.Friendship, relation.Romance, relation.IsDating);
                }
            foreach (var change in pending.Values) {
                var other = SocialPairs.Other(change, subject);
                var target = directory.FirstOrDefault(item => SocialPairs.IsSameSim(item.Reference, other));
                if (target != null) yield return target.Name + " · " + RelationshipDraft.Describe(change.Friendship,
                    change.Romance, change.Dating ?? false) + L(" · 변경 예약", " · Edit queued");
            }
        }
    }
}
