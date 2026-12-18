using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class SimSkillsWorkspace
    {
        private Label careerCatalogTitle, careerSearchLabel, careerRankLabel, careerSelectionHint;
        private TextBox careerSearch;
        private ListBox careerResults;
        private ComboBox careerRank;
        private RelationshipChip chooseCareer;
        private CareerGroup[] careerGroups = new CareerGroup[0];
        private bool bindingCareerCatalog;

        private void BuildCareerCatalog()
        {
            careerCatalogTitle = Caption(L("직업 선택", "Choose a career"), true);
            careerSearchLabel = Caption(L("직업·분야 검색", "Search careers and branches"));
            careerSearch = NameBox(careerSearchLabel.Text);
            careerSearch.Name = "SearchSimCareers";
            careerResults = new ListBox {
                Name = "SimCareerResults", AccessibleName = L("지원 직업과 세부 분야", "Available careers and branches"),
                BackColor = PanelSurface, ForeColor = MapStyle.Ink, Font = MapStyle.Body,
                BorderStyle = BorderStyle.None, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed
            };
            careerResults.DrawItem += PaintCareerOption;
            careerRankLabel = Caption(L("직급·레벨 설정", "Rank and level"));
            careerRank = new ComboBox {
                Name = "CareerRank", DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
                Font = MapStyle.Body, FormattingEnabled = true, AccessibleName = careerRankLabel.Text
            };
            careerRank.Format += (sender, args) => {
                var level = args.ListItem as CareerChoice;
                if (level != null) args.Value = RankName(level);
            };
            careerSelectionHint = Caption(String.Empty);
            chooseCareer = new RelationshipChip(L("✓ 직업·레벨 선택", "✓ Select career and level")) {
                Name = "ConfirmCareer", Face = Color.FromArgb(41, 116, 117),
                Border = Color.FromArgb(35, 108, 109), ForeColor = Color.White
            };
            left.Controls.AddRange(new Control[] { careerCatalogTitle, careerSearchLabel, careerSearch,
                careerResults, careerRankLabel, careerRank, careerSelectionHint, chooseCareer });
            careerSearch.TextChanged += (sender, args) => FilterCareerCatalog(null);
            careerResults.SelectedIndexChanged += (sender, args) => {
                if (!bindingCareerCatalog) RefreshCareerRankControl(true);
            };
            careerRank.SelectedIndexChanged += (sender, args) => {
                if (!bindingCareerCatalog) UpdateCareerSelection();
            };
            chooseCareer.Click += (sender, args) => SelectCareerRank();
        }

        private void PaintCareerOption(object sender, DrawItemEventArgs args)
        {
            if (args.Index < 0) return;
            var group = (CareerGroup)careerResults.Items[args.Index];
            var first = group.Levels[0];
            bool active = (args.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(active ? Color.FromArgb(227, 240, 242) : PanelSurface))
                args.Graphics.FillRectangle(brush, args.Bounds);
            var nameBounds = new Rectangle(args.Bounds.Left + P(9), args.Bounds.Top + P(3),
                Math.Max(1, args.Bounds.Width - P(18)), P(24));
            var detailBounds = new Rectangle(nameBounds.Left, nameBounds.Bottom,
                nameBounds.Width, P(21));
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(args.Graphics, group.ToString(), MapStyle.Button, nameBounds, MapStyle.Ink, flags);
            string rankRange = first.UserLevel == group.Levels.Last().UserLevel
                ? String.Format(L("레벨 {0}", "Level {0}"), first.UserLevel)
                : String.Format(L("레벨 {0}–{1}", "Levels {0}–{1}"), first.UserLevel, group.Levels.Last().UserLevel);
            TextRenderer.DrawText(args.Graphics, rankRange, MapStyle.Body, detailBounds, MapStyle.SoftInk, flags);
            args.DrawFocusRectangle();
        }

        private void LayoutCareerCatalog()
        {
            int pad = P(18);
            int width = Math.Max(1, left.Width - pad * 2);
            careerCatalogTitle.SetBounds(pad, P(9), width, P(41));
            careerSearchLabel.SetBounds(pad, careerCatalogTitle.Bottom + P(8), width, P(23));
            careerSearch.SetBounds(pad, careerSearchLabel.Bottom + P(3), width, P(31));
            careerResults.ItemHeight = P(49);
            chooseCareer.SetBounds(pad, left.Height - pad - P(37), width, P(37));
            careerSelectionHint.SetBounds(pad, chooseCareer.Top - P(33), width, P(29));
            careerRank.SetBounds(pad, careerSelectionHint.Top - P(33), width, P(29));
            careerRank.DropDownWidth = Math.Max(width, P(300));
            careerRankLabel.SetBounds(pad, careerRank.Top - P(27), width, P(23));
            careerResults.SetBounds(pad, careerSearch.Bottom + P(10), width,
                Math.Max(1, careerRankLabel.Top - careerSearch.Bottom - P(18)));
        }

        private void FillCareerCatalog()
        {
            var member = selected;
            careerGroups = member == null ? new CareerGroup[0] : member.CareerChoices
                .GroupBy(choice => Tuple.Create(choice.CareerId, choice.TrackId)).Select(group => {
                    var levels = group.OrderBy(choice => choice.UserLevel).ToArray();
                    return new CareerGroup { Levels = levels, SearchText = String.Join(" ", levels.Select(choice =>
                        String.Join(" ", choice.KoreanCareer, choice.EnglishCareer, choice.KoreanTrack, choice.EnglishTrack,
                            choice.KoreanRank, choice.EnglishRank, choice.Pack, choice.Category,
                            choice.CareerId.ToString(CultureInfo.InvariantCulture)))) };
                }).OrderBy(group => group.Levels[0].Category == "AdultPartTime" || group.Levels[0].Category == "TeenPartTime")
                .ThenBy(group => group.ToString(), StringComparer.CurrentCultureIgnoreCase).ToArray();
            var current = member == null ? null : member.Careers.FirstOrDefault(job =>
                job.IsOccupation && job.Level.HasValue && job.CanEdit);
            bindingCareerCatalog = true;
            careerSearch.Text = String.Empty;
            bindingCareerCatalog = false;
            FilterCareerCatalog(current);
        }

        private void FilterCareerCatalog(SimSkillsCareer preferred)
        {
            if (bindingCareerCatalog) return;
            var previous = careerResults.SelectedItem as CareerGroup;
            string[] words = careerSearch.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var matches = careerGroups.Where(group => words.All(word =>
                group.SearchText.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                group.ToString().IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0)).ToArray();
            bindingCareerCatalog = true;
            careerResults.BeginUpdate();
            careerResults.Items.Clear();
            careerResults.Items.AddRange(matches);
            CareerGroup desired = preferred == null ? matches.FirstOrDefault(group => group == previous) :
                matches.FirstOrDefault(group => group.Levels[0].TrackId == preferred.TrackId &&
                    group.Levels[0].CareerId == preferred.CareerId) ??
                matches.FirstOrDefault(group => group.Levels[0].CareerId == preferred.CareerId);
            if (desired != null) careerResults.SelectedItem = desired;
            else if (matches.Length > 0) careerResults.SelectedIndex = 0;
            careerResults.EndUpdate();
            bindingCareerCatalog = false;
            RefreshCareerRankControl(true);
        }

        private void RefreshCareerRankControl(bool reset)
        {
            if (careerResults == null) return;
            if (reset) {
                var group = careerResults.SelectedItem as CareerGroup;
                var oldRank = careerRank.SelectedItem as CareerChoice;
                bindingCareerCatalog = true;
                careerRank.Items.Clear();
                if (group != null) {
                    careerRank.Items.AddRange(group.Levels);
                    var job = CurrentCareer(group.Levels[0]);
                    var previous = group.Levels.FirstOrDefault(level => oldRank != null &&
                        level.CareerId == oldRank.CareerId && level.TrackId == oldRank.TrackId &&
                        level.UserLevel == oldRank.UserLevel);
                    var current = job == null ? null : group.Levels.FirstOrDefault(level => level.UserLevel == job.Level);
                    careerRank.SelectedItem = current ?? previous ?? group.Levels[0];
                }
                bindingCareerCatalog = false;
            }
            UpdateCareerSelection();
        }

        private SimSkillsCareer CurrentCareer(CareerChoice choice)
        {
            return selected == null || choice == null ? null : selected.Careers.FirstOrDefault(job =>
                job.CareerId == choice.CareerId && job.Level.HasValue);
        }

        private void UpdateCareerSelection()
        {
            var choice = careerRank.SelectedItem as CareerChoice;
            var job = CurrentCareer(choice);
            string blocked = selected == null ? null : selected.CareerAdditionBlockedReason;
            if (job != null && job.CanEdit) blocked = null;
            else if (job != null) blocked = job.BlockReason ?? L("이 직업은 현재 변경할 수 없습니다.", "This career cannot currently be edited.");
            careerRank.Enabled = choice != null;
            chooseCareer.Enabled = choice != null && String.IsNullOrEmpty(blocked) &&
                (job == null || job.TrackId != choice.TrackId || job.Level != choice.UserLevel);
            careerSelectionHint.Text = blocked ?? (choice == null ? L("선택할 수 있는 직업 없음", "No selectable careers") :
                job != null && job.TrackId == choice.TrackId && job.Level == choice.UserLevel ?
                    L("현재 설정된 직업·레벨입니다.", "Current career and level.") : CareerName(choice));
            tips.SetToolTip(careerSelectionHint, careerSelectionHint.Text);
        }

        private void SelectCareerForEditing(SimSkillsCareer job)
        {
            bindingCareerCatalog = true;
            careerSearch.Text = String.Empty;
            bindingCareerCatalog = false;
            FilterCareerCatalog(job);
            if (careerRank.CanFocus) careerRank.Focus();
        }

        private void SelectCareerRank()
        {
            var choice = careerRank.SelectedItem as CareerChoice;
            if (!chooseCareer.Enabled || selected == null || choice == null) return;
            if (StageCareerChoice(selected, CurrentCareer(choice), choice)) RefreshCareers();
        }

        private void LayoutCareerDetails()
        {
            if (detailViewport.Width < P(104)) return;
            int width = detailViewport.Width;
            int height = PositionCareerDetails(width);
            if (height > detailViewport.Height) {
                width = Math.Max(1, width - MapStyle.VerticalScrollWidth(detailViewport) - P(4));
                height = PositionCareerDetails(width);
            }
            detailBody.Size = new Size(width, height);
            detailViewport.AutoScrollMinSize = new Size(0, height);
        }

        private int PositionCareerDetails(int width)
        {
            int pictureWidth = Math.Min(P(200), width * 37 / 100);
            int pictureHeight = Math.Min(P(155), pictureWidth * 6 / 5);
            portrait.SetBounds(0, P(5), pictureWidth, pictureHeight);
            int x = portrait.Right + P(17), nameWidth = Math.Max(1, width - x);
            identity.SetBounds(x, P(7), nameWidth, P(43));
            speciesAge.SetBounds(x, identity.Bottom, nameWidth, P(28));
            return PositionCareers(Math.Max(portrait.Bottom, speciesAge.Bottom) + P(15), width) + P(8);
        }
    }
}
