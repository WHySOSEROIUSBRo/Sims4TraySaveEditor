using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SimsTrayPlanner
{
    internal sealed partial class PlannerForm
    {
        private readonly Panel stage = new MapStage { Dock = DockStyle.Fill };

        private sealed class MapStage : Panel
        {
            protected override CreateParams CreateParams
            {
                get {
                    var parameters = base.CreateParams;
                    const int composited = 0x02000000;
                    parameters.ExStyle |= composited;
                    return parameters;
                }
            }
        }
        private readonly ToolTip tooltips = new ToolTip { InitialDelay = 390, AutoPopDelay = 6000, OwnerDraw = true };
        private readonly ContextMenuStrip worldMenu = new ContextMenuStrip { Font = MapStyle.Body };
        private readonly ContextMenuStrip actionsMenu = new ContextMenuStrip { Font = MapStyle.Body };
        private readonly ContextMenuStrip lotResetMenu = new ContextMenuStrip { Font = MapStyle.Body };
        private GelButton resetLots;
        private GelButton worldButton, koreanButton, englishButton;
        private readonly Timer chromeTimer = new Timer { Interval = 15 };
        private readonly UiSlideLayer chromeFrames = new UiSlideLayer();
        private readonly Stopwatch chromeElapsed = new Stopwatch();
        private Bitmap chromeIntroMap, chromeBackdrop;
        private int chromeBackdropVersion;
        private bool chromeScheduled, startupFinished;
        private float chromeSlide = 1;

        private static string L(string ko, string en) { return EditorLocale.Text(ko, en); }
        private static string LF(string ko, string en, params object[] args) { return EditorLocale.Format(ko, en, args); }

        private GelButton Chip(MapIcon symbol, bool primary = false, string art = null)
        {
            var button = new GelButton { Symbol = symbol, Highlighted = primary,
                Art = art == null ? null : MapStyle.IconArtwork(art),
                BackdropPainter = PaintChromeBackground,
                ClickBlocked = () => chromeSlide > 0 || activeLotTool != null || (familyWorkspace != null && familyWorkspace.Visible) };
            stage.Controls.Add(button);
            return button;
        }

        private void BuildLayout()
        {
            ReadLanguage();
            SuspendLayout();
            Controls.Add(stage);
            map.Dock = DockStyle.Fill;
            stage.Controls.Add(map);
            map.DrawToolbar = DrawChromeRails;
            map.FramePainted = OnMapFramePainted;
            chromeTimer.Tick += (sender, args) => {
                double fraction = Math.Min(1, chromeElapsed.Elapsed.TotalMilliseconds / 570);
                chromeSlide = (float)(1d - fraction * fraction * (3d - 2d * fraction));
                if (fraction >= 1) FinishChrome();
                else chromeFrames.PaintFrame(1 - chromeSlide);
            };
            tooltips.Popup += SizeChromeTip;
            tooltips.Draw += DrawChromeTip;

            worldName.Font = MapStyle.Heading;
            ((MapPill)worldName).WrapText = true;
            worldDetail.Font = saveCaption.Font = notice.Font = MapStyle.Body;
            worldName.ForeColor = MapStyle.Ink;
            worldDetail.ForeColor = saveCaption.ForeColor = notice.ForeColor = MapStyle.SoftInk;
            stage.Controls.AddRange(new Control[] { worldName, worldDetail, saveCaption, notice });
            foreach (var pill in new[] { worldName, worldDetail, saveCaption, notice }.OfType<MapPill>())
                pill.BackdropPainter = PaintChromeBackground;
            saveCaption.TextChanged += (sender, args) => SetTip(saveCaption, saveCaption.Text);
            worldButton = Chip(MapIcon.Globe, true);
            previous = Chip(MapIcon.Left);
            next = Chip(MapIcon.Right);
            newSave = Chip(MapIcon.Save, true, "newSave");
            saveChanges = Chip(MapIcon.Save, true, "save");
            loadSave = Chip(MapIcon.Folder, false, "load");
            libraryMenu = Chip(MapIcon.People, false, "library");
            moreMenu = Chip(MapIcon.Dots);
            lotList = Chip(MapIcon.List, false, "lots");
            quick = Chip(MapIcon.Shuffle, true, "quick");
            resetLots = Chip(MapIcon.None, false, "reset");
            familyEdit = Chip(MapIcon.Home, false, "funds");
            skillEdit = Chip(MapIcon.Pencil, false, "skills");
            careerEdit = Chip(MapIcon.Pencil, false, "career");
            careerEdit.Name = "CareerEdit";
            relationView = Chip(MapIcon.Link, false, "relationship");
            genealogyView = Chip(MapIcon.Link, false, "genealogy");
            lotEdit = Chip(MapIcon.Home, false, "lotEdit");
            ((GelButton)lotEdit).Informational = true;
            lotEdit.TabStop = false;
            queueMenu = Chip(MapIcon.List);
            draftHistoryButton = Chip(MapIcon.None);
            draftHistoryButton.Enabled = false;
            export = new Button();
            koreanButton = Chip(MapIcon.None);
            englishButton = Chip(MapIcon.None);
            koreanButton.Bookmark = englishButton.Bookmark = true;
            lotCard.Visible = false;
            stage.Controls.Add(lotCard);
            ConnectFamilyWorkspace();
            stage.Controls.Add(chromeFrames);
            map.SendToBack();

            stage.Resize += (sender, args) => {
                if (chromeFrames.Visible) FinishChrome();
                LayoutChrome();
            };
            map.Resize += (sender, args) => PositionBubble();
            worldButton.Click += (sender, args) => SelectWorldMenu();
            previous.Click += (sender, args) => Navigate(-1);
            next.Click += (sender, args) => Navigate(1);
            newSave.Click += async (sender, args) => await CreateDefaultSave();
            saveChanges.Click += async (sender, args) => await CreateSave();
            loadSave.Click += async (sender, args) => await PickSave();
            libraryMenu.Click += async (sender, args) => await ManageLibrary();
            moreMenu.Click += (sender, args) => ShowActionsMenu();
            lotList.Click += (sender, args) => OpenLotList();
            koreanButton.Click += (sender, args) => ChangeLanguage(false);
            englishButton.Click += (sender, args) => ChangeLanguage(true);
            map.LotSelected += ChooseLot;
            map.BuildingSelected += ChooseBuilding;
            lotCard.Dismissed += CloseCard;
            lotCard.PlaySelectionRequested += async () => await TogglePlayHousehold();
            lotCard.PickLibrary += async () => await OpenWorkspaceFromTray(1);
            lotCard.PickDirect += async () => await OpenWorkspaceFromTray(0);
            lotCard.OpenFamily += OpenLotFamilyDetail;
            lotCard.AddMember += OpenLotMemberPicker;
            lotCard.KickResident += async () => await ToggleResidentEviction();
            lotCard.PickSaved += async () => await PickExistingFamily();
            lotCard.RemovePlacement += RemoveSelectedPlacement;
            familyEdit.Click += async (sender, args) => await OpenLotHouseholdEditor(HouseholdEditorSection.Funds);
            skillEdit.Click += async (sender, args) => await OpenLotHouseholdEditor(HouseholdEditorSection.Skills);
            careerEdit.Click += async (sender, args) => await OpenLotSimSkills(true);
            relationView.Click += async (sender, args) => await OpenLotRelationshipEditor();
            genealogyView.Click += async (sender, args) => await OpenLotGenealogyEditor();
            quick.Click += async (sender, args) => await Randomize();
            resetLots.Click += (sender, args) => ShowLotResetMenu();
            queueMenu.Click += (sender, args) => OpenQueue();
            draftHistoryButton.Click += (sender, args) => ShowDraftHistory();
            export.Click += (sender, args) => ExportPlan();
            TranslateChrome();
            ResumeLayout(true);
            LayoutChrome();
        }

        private void TranslateChrome()
        {
            Text = L("심즈 4 · 마을 세이브 편집기", "The Sims 4 · World Save Editor");
            Font = MapStyle.Body;
            worldName.Font = MapStyle.Heading;
            worldDetail.Font = saveCaption.Font = notice.Font = MapStyle.Body;
            foreach (GelButton button in stage.Controls.OfType<GelButton>()) button.Font = MapStyle.Button;
            worldButton.Text = L("월드", "Worlds");
            newSave.Text = L("새 세이브", "New save");
            saveChanges.Text = L("세이브 저장하기", "Save changes");
            loadSave.Text = L("불러오기", "Load");
            libraryMenu.Text = L("라이브러리", "Library");
            lotList.Text = L("부지 목록", "Lots");
            quick.Text = L("빠른 마을 편집", "Quick move");
            familyEdit.Text = L("가족·자금", "Household");
            skillEdit.Text = L("심·기술", "Sims & skills");
            careerEdit.Text = L("직업", "Career");
            relationView.Text = L("관계", "Relations");
            genealogyView.Text = L("혈연", "Family tree");
            export.Text = L("CSV 저장", "Export CSV");
            koreanButton.Text = "한국어";
            englishButton.Text = "EN";
            draftHistoryButton.Text = L("되돌리기", "Undo");
            koreanButton.Highlighted = !EditorLocale.English;
            englishButton.Highlighted = EditorLocale.English;
            koreanButton.Invalidate();
            englishButton.Invalidate();
            SetTip(worldButton, L("월드 선택", "Select a world"));
            SetTip(previous, L("이전 지역", "Previous world"));
            SetTip(next, L("다음 지역", "Next world"));
            SetTip(moreMenu, L("추가 메뉴", "More actions"));
            SetTip(koreanButton, "한국어");
            SetTip(englishButton, "English");
            SetTip(draftHistoryButton, L("되돌리기·다시 적용\n이 세이브의 최근 편집을 되돌리거나 복원합니다.",
                "Undo and redo\nUndo or restore recent edits for this save."));
            SetTip(newSave, L("새로운 세이브 생성\n기본 NPC가 사는 새 마을을 엽니다.", "New save\nStart a new world with the default households."));
            SetTip(saveChanges, L("세이브 저장하기\n입주 예약과 변경을 새 슬롯에 저장합니다.", "Save changes\nWrite queued moves and edits to a new slot."));
            SetTip(loadSave, L("세이브 불러오기\n편집할 세이브 파일을 엽니다.", "Load save\nChoose a save file to edit."));
            SetTip(libraryMenu, L("캐릭터 라이브러리\nTray 가족 미리보기와 라이브러리를 관리합니다.", "Household library\nManage your Tray households and library."));
            SetTip(lotList, L("부지 목록(땅)\n이 월드의 부지를 찾아 지도에서 선택합니다.", "Lot list\nFind and select a lot in this world."));
            SetTip(quick, L("빠른 마을 편집\n라이브러리 가족을 빈 부지에 무작위로 예약합니다.", "Quick world edit\nQueue library households for random vacant homes."));
            SetTip(resetLots, L("부지 초기화\n모든 예약을 취소하거나 선택한 범위의 부지를 비웁니다.", "Reset lots\nCancel all reservations or clear residential lots in a chosen scope."));
            SetTip(skillEdit, L("기술 / 스킬\n선택한 심의 기술 레벨, 상태와 특성을 편집합니다.", "Skills\nEdit skill levels, Sim state and traits."));
            SetTip(careerEdit, L("직업\n직업·직급·학교 등록 상태를 편집합니다.", "Career\nEdit occupations, career levels and school enrollment."));
            SetTip(relationView, L("인간관계\n다른 가구의 심과 친구·연인 관계를 설정합니다.",
                "Relationships\nSet friendship and dating with Sims from other households."));
            SetTip(genealogyView, L("혈연\n심의 세대와 가족 연결을 편집합니다.", "Family tree\nEdit generations and family links."));
            SetTip(familyEdit, L("가족 자금\n거주 가족의 자금과 가구 정보를 편집합니다.", "Household funds\nEdit the household’s funds and information."));
            SetTip(lotEdit, L("부지편집 (구현중)\n부지 유형과 건축 편집을 준비하고 있습니다.", "Edit lot (in progress)\nLot type and building edits are being prepared."));
        }

        private void SetTip(Control control, string text)
        {
            control.AccessibleName = text.Split('\n')[0];
            int divider = text.IndexOf('\n');
            control.AccessibleDescription = divider < 0 ? null : text.Substring(divider + 1);
            tooltips.SetToolTip(control, text);
        }

        private void SizeChromeTip(object sender, PopupEventArgs args)
        {
            if (args.AssociatedControl == null) return;
            string[] lines = tooltips.GetToolTip(args.AssociatedControl).Split('\n');
            using (Graphics graphics = args.AssociatedControl.CreateGraphics()) {
                int width = 0, height = ChromePixels(14);
                for (int index = 0; index < lines.Length; index++) {
                    Font font = index == 0 ? MapStyle.Button : MapStyle.Body;
                    Size line = TextRenderer.MeasureText(graphics, lines[index], font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                    width = Math.Max(width, line.Width);
                    height += line.Height;
                }
                args.ToolTipSize = new Size(width + ChromePixels(24), height);
            }
        }

        private void DrawChromeTip(object sender, DrawToolTipEventArgs args)
        {
            args.Graphics.Clear(Color.FromArgb(250, 254, 255));
            using (var pen = new Pen(Color.FromArgb(147, 182, 203))) args.Graphics.DrawRectangle(pen, 0, 0, args.Bounds.Width - 1, args.Bounds.Height - 1);
            string[] lines = args.ToolTipText.Split('\n');
            int y = ChromePixels(7);
            for (int index = 0; index < lines.Length; index++) {
                Font font = index == 0 ? MapStyle.Button : MapStyle.Body;
                TextRenderer.DrawText(args.Graphics, lines[index], font, new Point(ChromePixels(10), y),
                    index == 0 ? MapStyle.Ink : MapStyle.SoftInk, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                y += TextRenderer.MeasureText(args.Graphics, lines[index], font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Height;
            }
        }

        private void OnMapFramePainted(bool actualPhoto)
        {
            if (chromeScheduled || (!actualPhoto && !startupFinished) || IsDisposed || !IsHandleCreated) return;
            chromeScheduled = true;
            BeginInvoke(new Action(() => {
                if (IsDisposed) return;
                LayoutChrome();
                if (actualPhoto && SystemInformation.IsMenuAnimationEnabled) StartChrome();
                else FinishChrome();
            }));
        }

        private void StartChrome()
        {
            chromeIntroMap = map.CaptureFrame(false);
            if (chromeIntroMap == null) { FinishChrome(); return; }
            chromeFrames.BeginFrame(0, (graphics, clip, progress) => {
                UiSlideLayer.PaintMap(graphics, chromeIntroMap, stage.ClientSize);
                DrawChromeRails(graphics, (int)Math.Round(-ChromePixels(130) * (1 - progress)),
                    (int)Math.Round(ChromePixels(100) * (1 - progress)));
            });
            foreach (Control control in stage.Controls.Cast<Control>().Where(item => item.Visible))
            {
                Action<Graphics> draw = ChromeDrawer(control);
                if (draw == null) continue;
                Point from = control == previous ? new Point(-ChromePixels(130), 0) :
                    control == next ? new Point(ChromePixels(100), 0) :
                    new Point(0, control.Top < stage.Height / 2 ? -ChromePixels(130) : ChromePixels(100));
                chromeFrames.CapturePart(control, from, 0, draw: draw);
            }
            chromeFrames.ShowFrames();
            chromeElapsed.Restart();
            chromeTimer.Start();
        }

        private void FinishChrome()
        {
            chromeSlide = 0;
            chromeTimer.Stop();
            chromeFrames.EndFrames();
            if (chromeIntroMap != null) { chromeIntroMap.Dispose(); chromeIntroMap = null; }
            InvalidateChromeBackdrop();
            map.Invalidate();
            stage.Refresh();
        }

        private static Action<Graphics> ChromeDrawer(Control control)
        {
            var button = control as GelButton;
            if (button != null) return button.DrawSnapshot;
            var pill = control as MapPill;
            return pill == null ? (Action<Graphics>)null : pill.DrawSnapshot;
        }

        private void PaintChromeBackground(Control control, Graphics graphics)
        {
            if (chromeBackdrop == null || chromeBackdropVersion != map.PaintSequence || chromeBackdrop.Size != map.ClientSize) {
                InvalidateChromeBackdrop();
                chromeBackdrop = map.CaptureFrame(true);
                chromeBackdropVersion = map.PaintSequence;
            }
            if (chromeBackdrop == null) graphics.Clear(stage.BackColor);
            else {
                graphics.DrawImageUnscaled(chromeBackdrop, map.Left - control.Left, map.Top - control.Top);
            }
        }

        private void InvalidateChromeBackdrop()
        {
            if (chromeBackdrop != null) { chromeBackdrop.Dispose(); chromeBackdrop = null; }
        }

        private void DrawChromeRails(Graphics graphics) { DrawChromeRails(graphics, 0, 0); }

        private void DrawChromeRails(Graphics graphics, int upper, int lower)
        {
            if (worldButton == null) return;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var all = new[] { newSave, saveChanges, loadSave, libraryMenu, moreMenu };
            DrawRail(graphics, all, upper);
            DrawRail(graphics, BottomRailButtons().Where(button => button.Visible).ToArray(), lower);
        }

        private Button[] BottomRailButtons()
        {
            return new[] { quick, resetLots, skillEdit, careerEdit, relationView, genealogyView, lotEdit, familyEdit };
        }

        private void DrawRail(Graphics graphics, Button[] controls, int offset)
        {
            if (controls.Length == 0) return;
            Rectangle area = controls[0].Bounds;
            for (int index = 1; index < controls.Length; index++) area = Rectangle.Union(area, controls[index].Bounds);
            area.Inflate(ChromePixels(7), ChromePixels(5));
            area.Offset(0, offset);
            using (var shape = MapStyle.Round(area, area.Height / 2f))
            using (var fill = new SolidBrush(Color.FromArgb(226, 248, 252, 255)))
            using (var rim = new Pen(Color.FromArgb(155, 57, 75, 76), MapStyle.DevicePixels(stage, 1F))) {
                graphics.FillPath(fill, shape);
                graphics.DrawPath(rim, shape);
            }
        }

        private void LayoutChrome()
        {
            if (worldButton == null || stage.ClientSize.Width < 2) return;
            int width = stage.ClientSize.Width, height = stage.ClientSize.Height;
            int margin = ChromePixels(16), icon = ChromePixels(width < ChromePixels(840) ? 42 : 48), gap = ChromePixels(9);
            int upper = chromeScheduled ? 0 : -ChromePixels(130), lower = chromeScheduled ? 0 : ChromePixels(100);
            int worldWidth = Math.Min(ChromePixels(117), Math.Max(ChromePixels(80), width / 6));
            worldButton.SetBounds(margin, ChromePixels(14) + upper, worldWidth, icon);
            previous.SetBounds(margin + upper, (height - icon) / 2, icon, icon);
            next.SetBounds(width - margin - icon + lower, (height - icon) / 2, icon, icon);
            int right = width - margin;
            foreach (Button button in new[] { moreMenu, libraryMenu, loadSave, saveChanges, newSave })
            {
                right -= icon;
                button.SetBounds(right, ChromePixels(14) + upper, icon, icon);
                right -= gap;
            }
            int titleLeftBound = worldButton.Right + gap;
            int titleRightBound = right - gap;
            int titleCapacity = Math.Min(ChromePixels(375), Math.Max(1, titleRightBound - titleLeftBound));
            int titleWidth = titleCapacity;
            int titleHeight = ChromePixels(38);
            int slotWidth = ChromePixels(188);
            if (stage.IsHandleCreated) {
                using (Graphics graphics = stage.CreateGraphics()) {
                    const TextFormatFlags single = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                    int heading = TextRenderer.MeasureText(graphics, worldName.Text, worldName.Font, Size.Empty, single).Width;
                    int counts = TextRenderer.MeasureText(graphics, worldDetail.Text, worldDetail.Font, Size.Empty, single).Width;
                    int slot = TextRenderer.MeasureText(graphics, saveCaption.Text, saveCaption.Font, Size.Empty, single).Width;
                    slotWidth = Math.Min(ChromePixels(240), Math.Max(ChromePixels(94), slot + ChromePixels(21)));
                    titleWidth = Math.Min(titleCapacity, Math.Max(ChromePixels(196), Math.Max(heading, counts) + ChromePixels(29)));
                    var measured = TextRenderer.MeasureText(graphics, worldName.Text, worldName.Font,
                        new Size(Math.Max(1, titleWidth - ChromePixels(24)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    titleHeight = Math.Max(titleHeight, measured.Height + ChromePixels(10));
                }
            }
            int furthestTitle = Math.Max(titleLeftBound, titleRightBound - titleWidth);
            bool slotInTopRow = furthestTitle - titleLeftBound - gap >= ChromePixels(109);
            int minimumTitle = titleLeftBound;
            if (slotInTopRow && !String.IsNullOrWhiteSpace(saveCaption.Text))
                minimumTitle = Math.Min(furthestTitle, titleLeftBound + slotWidth + gap);
            int titleLeft = Clamp((width - titleWidth) / 2, minimumTitle, furthestTitle);
            worldName.SetBounds(titleLeft, ChromePixels(10) + upper, titleWidth, titleHeight);
            worldDetail.SetBounds(titleLeft, worldName.Bottom + ChromePixels(3), titleWidth,
                Math.Max(ChromePixels(23), worldDetail.Font.Height + ChromePixels(6)));
            worldDetail.Visible = !String.IsNullOrEmpty(worldDetail.Text);
            int slotHeight = Math.Max(ChromePixels(24), saveCaption.Font.Height + ChromePixels(6));
            if (slotInTopRow)
            {
                int actualSlotWidth = Math.Max(1, Math.Min(slotWidth, titleLeft - titleLeftBound - gap));
                saveCaption.SetBounds(titleLeft - gap - actualSlotWidth, worldName.Top + (titleHeight - slotHeight) / 2,
                    actualSlotWidth, slotHeight);
            }
            else
            {
                int leftColumnWidth = Math.Max(1, titleLeft - margin - gap);
                saveCaption.SetBounds(margin, worldButton.Bottom + ChromePixels(5), Math.Min(slotWidth, leftColumnWidth), slotHeight);
            }
            saveCaption.Visible = !String.IsNullOrWhiteSpace(saveCaption.Text);
            koreanButton.SetBounds(margin, height - ChromePixels(45) + lower, ChromePixels(68), ChromePixels(39));
            englishButton.SetBounds(margin + ChromePixels(72), height - ChromePixels(45) + lower, ChromePixels(50), ChromePixels(39));
            draftHistoryButton.SetBounds(margin, koreanButton.Top - ChromePixels(39), ChromePixels(104), ChromePixels(33));
            int bottomY = height - icon - ChromePixels(10) + lower;
            lotList.SetBounds(width - margin - icon, bottomY, icon, icon);
            queueMenu.SetBounds(lotList.Left - ChromePixels(122), bottomY + ChromePixels(3), ChromePixels(115), ChromePixels(37));
            var bottom = BottomRailButtons().Where(item => item.Visible).ToList();
            int railLeft = englishButton.Right + ChromePixels(12);
            int railRight = queueMenu.Left - ChromePixels(12);
            int railGap = Math.Min(gap, Math.Max(ChromePixels(3), (railRight - railLeft) / Math.Max(1, bottom.Count * 5)));
            int railIcon = Math.Min(icon, Math.Max(1, (railRight - railLeft -
                Math.Max(0, bottom.Count - 1) * railGap) / Math.Max(1, bottom.Count)));
            int total = bottom.Count * railIcon + Math.Max(0, bottom.Count - 1) * railGap;
            int x = Clamp((width - total) / 2, railLeft, Math.Max(railLeft, railRight - total));
            foreach (var button in bottom)
            {
                button.SetBounds(x, bottomY + (icon - railIcon) / 2, railIcon, railIcon);
                x += railIcon + railGap;
            }
            int statusWidth = Math.Min(ChromePixels(584), Math.Max(ChromePixels(270), width - ChromePixels(480)));
            int statusHeight = Math.Max(ChromePixels(24), notice.Font.Height + ChromePixels(7));
            notice.SetBounds((width - statusWidth) / 2, bottomY - statusHeight - ChromePixels(7), statusWidth, statusHeight);
            notice.Visible = !String.IsNullOrWhiteSpace(notice.Text);
            PositionBubble();
            InvalidateChromeBackdrop();
            map.Invalidate();
        }

        private void PositionBubble()
        {
            if (selectedLot == null || !lotCard.Visible || stage.ClientSize.Width < 2 || map.IsLoading ||
                activeLotTool != null || (familyWorkspace != null && familyWorkspace.Visible)) return;
            PointF anchor = map.PhotoTargetAnchor(selectedLot.ZoneId) ??
                new PointF(stage.ClientSize.Width / 2f, stage.ClientSize.Height / 2f);
            int inset = ChromePixels(12), gap = ChromePixels(11);
            int width = Math.Min(ChromePixels(363), Math.Max(1, stage.ClientSize.Width - 2 * inset));
            int minimumY = Math.Max(ChromePixels(71), worldDetail.Visible ? worldDetail.Bottom + gap : worldName.Bottom + gap);
            int bottom = Math.Max(minimumY + 1, stage.ClientSize.Height - ChromePixels(83));
            int height = Math.Min(lotCard.PreferredBubbleHeightFor(width), bottom - minimumY);
            int x = Clamp((int)anchor.X - width / 2, inset, stage.ClientSize.Width - width - inset);
            int above = (int)anchor.Y - height - gap;
            int below = (int)anchor.Y + gap;
            int maximumY = bottom - height;
            bool pointUp = above < minimumY && below <= maximumY;
            int y = Clamp(pointUp ? below : above, minimumY, maximumY);
            if (!pointUp && above < minimumY && below > maximumY)
            {
                // Near the middle, the bubble can move to the side without moving the underlying map.
                int side = (int)anchor.X + ChromePixels(30);
                if (side + width > stage.ClientSize.Width - inset) side = (int)anchor.X - width - ChromePixels(30);
                x = Clamp(side, inset, stage.ClientSize.Width - width - inset);
                y = Clamp((int)anchor.Y - ChromePixels(64), minimumY, maximumY);
            }
            lotCard.SetBounds(x, y, width, height);
            lotCard.PointAt((int)anchor.X - x, pointUp);
            lotCard.BringToFront();
        }

        private int ChromePixels(float logical) { return MapStyle.Pixels(stage, logical); }

        private static int Clamp(int value, int min, int max) { return Math.Max(min, Math.Min(max, value)); }

        private void SelectWorldMenu()
        {
            ReplaceMenuItems(worldMenu);
            for (int i = 0; i < worlds.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(EditorLocale.World(worlds[i])) { Checked = index == worldIndex };
                item.Click += (sender, args) => GoToWorld(index);
                worldMenu.Items.Add(item);
            }
            if (worldMenu.Items.Count > 0) worldMenu.Show(worldButton, new Point(0, worldButton.Height + 4));
        }

        private void ShowActionsMenu()
        {
            ReplaceMenuItems(actionsMenu);
            var profileItem = new ToolStripMenuItem(L("심즈 4 사용자 폴더…", "The Sims 4 user folder…"));
            profileItem.Click += async (sender, args) => await PickProfile();
            actionsMenu.Items.Add(profileItem);
            var listItem = new ToolStripMenuItem(L("부지 목록", "Lot list")) { Enabled = lotList.Enabled };
            listItem.Click += (sender, args) => OpenLotList();
            actionsMenu.Items.Add(listItem);
            var csv = new ToolStripMenuItem(L("배치표 CSV 저장", "Export placement CSV")) { Enabled = export.Enabled };
            csv.Click += (sender, args) => ExportPlan();
            actionsMenu.Items.Add(csv);
            var fontLicense = new ToolStripMenuItem(L("글꼴 라이선스", "Font license"));
            fontLicense.Click += (sender, args) => ShowFontLicense();
            actionsMenu.Items.Add(fontLicense);
            actionsMenu.Show(moreMenu, new Point(moreMenu.Width, moreMenu.Height + 4), ToolStripDropDownDirection.BelowLeft);
        }

        private void ShowLotResetMenu()
        {
            if (busy || snapshot == null) return;
            ReplaceMenuItems(lotResetMenu);
            var reservations = new ToolStripMenuItem(L("모든 예약 취소", "Cancel all reservations")) {
                Enabled = Queue().Count > 0 || EditQueue().Any(item => item.ZoneId.HasValue || item.EvictZoneId.HasValue)
            };
            reservations.Click += (sender, args) => CancelAllReservations();
            var clear = new ToolStripMenuItem(L("부지 비우기", "Clear residential lots")) { Enabled = CompatibleSave };
            var current = new ToolStripMenuItem(L("현재 월드…", "This world…")) { Enabled = CurrentWorld != null };
            current.Click += async (sender, args) => await ClearResidentialLots(false);
            var all = new ToolStripMenuItem(L("모든 월드…", "All worlds…"));
            all.Click += async (sender, args) => await ClearResidentialLots(true);
            clear.DropDownItems.Add(current);
            clear.DropDownItems.Add(all);
            lotResetMenu.Items.Add(reservations);
            lotResetMenu.Items.Add(clear);
            lotResetMenu.Show(resetLots, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        private void ShowFontLicense()
        {
            using (Stream stream = typeof(MapStyle).Assembly.GetManifestResourceStream("EditorFont.LINESeedKR-OFL.txt")) {
                if (stream == null) return;
                using (var reader = new StreamReader(stream))
                using (var dialog = new Form { Text = L("LINE Seed KR 글꼴 라이선스", "LINE Seed KR font license"),
                    ClientSize = new Size(ChromePixels(640), ChromePixels(420)), ShowInTaskbar = false,
                    StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false }) {
                    dialog.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                        ScrollBars = ScrollBars.Vertical, Text = reader.ReadToEnd(), Font = MapStyle.Body, ForeColor = MapStyle.Ink });
                    dialog.ShowDialog(this);
                }
            }
        }

        private static void ReplaceMenuItems(ContextMenuStrip menu)
        {
            while (menu.Items.Count > 0)
            {
                var item = menu.Items[0];
                menu.Items.RemoveAt(0);
                item.Dispose();
            }
        }

        private string LanguagePath
        {
            get { return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(membershipPath)), "map-language.txt"); }
        }

        private void ReadLanguage()
        {
            try { EditorLocale.English = File.Exists(LanguagePath) && File.ReadAllText(LanguagePath).Trim() == "en"; }
            catch (IOException) { EditorLocale.English = false; }
            catch (UnauthorizedAccessException) { EditorLocale.English = false; }
        }

        private void ChangeLanguage(bool english)
        {
            if (EditorLocale.English == english) return;
            EditorLocale.English = english;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LanguagePath));
                File.WriteAllText(LanguagePath, EditorLocale.Code);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            TranslateChrome();
            SetNotice("");
            if (Queue().Count != 0 || EditQueue().Count != 0) MarkDraftChanged();
            RefreshWorld();
            map.Invalidate();
        }

        private void DisposeChrome()
        {
            chromeTimer.Dispose();
            if (chromeIntroMap != null) chromeIntroMap.Dispose();
            InvalidateChromeBackdrop();
            tooltips.Dispose();
            actionsMenu.Dispose();
            lotResetMenu.Dispose();
            worldMenu.Dispose();
            if (export != null) export.Dispose();
        }
    }
}
