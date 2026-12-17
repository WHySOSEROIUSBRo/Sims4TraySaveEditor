using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private SaveSnapshot portraitSnapshot;
        private IReadOnlyList<TrayFamily> portraitTray;
        private ResidentPortraitStore portraitStore;
        private readonly Dictionary<ulong, ResidentPortraits> knownPortraits = new Dictionary<ulong, ResidentPortraits>();

        private sealed class ResidentPortraits
        {
            internal string Household;
            internal readonly Dictionary<ulong, string> Sims = new Dictionary<ulong, string>();
        }

        private void WriteSlotAndRecordPortraits(SaveSnapshot source, string target, string profileRoot,
            IReadOnlyList<TrayFamily> freshTray, IReadOnlyList<EditorSaveChange> changes)
        {
            var links = EditorSaveWriter.WriteWithTrayLinks(source.Path, target, Program.ManualSlot(target), source.Fingerprint, changes);
            if (links.AccountId == 0) return;
            try { new ResidentPortraitStore(membershipPath, profileRoot).Remember(links, freshTray); }
            catch (IOException) { }
            catch (System.UnauthorizedAccessException) { }
            catch (System.Security.SecurityException) { }
        }

        private string ResidentHouseholdPortrait(ExistingFamily resident) { return PortraitsFor(resident).Household; }

        private IDictionary<ulong, string> ResidentSimPortraits(ExistingFamily resident)
        {
            return PortraitsFor(resident).Sims;
        }

        private ResidentPortraits PortraitsFor(ExistingFamily resident)
        {
            if (snapshot == null || resident == null || !resident.RosterVerified) return new ResidentPortraits();
            if (portraitStore == null || portraitSnapshot != snapshot || portraitTray != tray)
            {
                portraitSnapshot = snapshot;
                portraitTray = tray;
                portraitStore = new ResidentPortraitStore(membershipPath, profile);
                knownPortraits.Clear();
            }
            ResidentPortraits photos;
            if (knownPortraits.TryGetValue(resident.Id, out photos)) return photos;
            photos = new ResidentPortraits();
            ulong account = portraitSnapshot.AccountId;
            foreach (var sim in resident.Roster)
            {
                string savedPhoto = portraitStore.SimPhoto(account, sim.Id, portraitTray);
                if (savedPhoto != null) photos.Sims[sim.Id] = savedPhoto;
            }
            if (photos.Sims.Count != resident.Roster.Count)
                foreach (var photo in TrayLibrary.FindResidentSimThumbnails(resident, portraitTray, true))
                    if (!photos.Sims.ContainsKey(photo.Key)) photos.Sims.Add(photo.Key, photo.Value);
            photos.Household = portraitStore.HouseholdPhoto(account, resident, portraitTray) ??
                TrayLibrary.FindResidentThumbnail(resident, portraitTray);
            if (photos.Household == null)
                photos.Household = resident.Roster.OrderByDescending(sim => sim.Id == resident.LastPlayedSimId)
                    .Where(sim => photos.Sims.ContainsKey(sim.Id)).Select(sim => photos.Sims[sim.Id]).FirstOrDefault();
            knownPortraits.Add(resident.Id, photos);
            return photos;
        }
    }
}
