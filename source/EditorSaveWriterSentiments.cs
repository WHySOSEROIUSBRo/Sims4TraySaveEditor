using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimsTrayPlanner
{
    internal static partial class EditorSaveWriter
    {
        private static void ValidateSentimentEdits(SocialSentimentEdit[] edits)
        {
            if (edits.Length > 64)
                throw new InvalidDataException("한 관계에 지정한 감정 편집이 너무 많습니다.");
            var seen = new HashSet<Tuple<bool, ulong>>();
            foreach (var edit in edits)
            {
                if (edit == null || SocialSentimentCatalog.Find(edit.Id) == null ||
                    !seen.Add(Tuple.Create(edit.FromFirst, edit.Id)))
                    throw new InvalidDataException("선택한 관계 감정을 확인할 수 없거나 같은 감정이 중복되어 있습니다.");
            }
        }

        private static ulong[] ReadSentimentIds(EditorSaveMessage directional)
        {
            if (directional == null) return new ulong[0];
            return directional.Messages(7).Select(track => track.Number(1, 0))
                .Where(id => SocialSentimentCatalog.Find(id) != null).Distinct().ToArray();
        }

        private static EditorSaveMessage FindSentimentTrack(EditorSaveMessage directional, ulong id)
        {
            return directional == null ? null : SingleRelationship(directional.Messages(7).Where(track => track.Number(1, 0) == id));
        }

        private static void ApplySentimentEdits(EditorSaveMessage pair, ulong firstId, SocialSentimentEdit[] edits)
        {
            // Game-written slots store the track on the feeling Sim and the companion bit on the other Sim.
            int firstSide = DirectionTo(pair, firstId);
            foreach (var edit in edits.OrderBy(item => item.Add))
            {
                int side = edit.FromFirst ? firstSide : OppositeRelationshipDirection(firstSide);
                var definition = SocialSentimentCatalog.Find(edit.Id);
                var directional = OptionalChild(pair, side);
                var track = FindSentimentTrack(directional, edit.Id);
                if (edit.Add)
                {
                    if (track == null)
                    {
                        if (ReadSentimentIds(directional).Length >= 4)
                            throw new InvalidDataException("한 심이 같은 상대에게 느끼는 감정은 최대 4개입니다. 기존 감정을 하나 지워 주세요.");
                        track = EditorSaveMessage.Parse(new byte[0]);
                        track.SetNumber(1, 0, edit.Id);
                        track.SetFloat(2, 100);
                        track.SetNumber(3, 0, 1);
                        track.SetFloat(4, 0);
                        EnsureChild(pair, side).AppendMessage(7, track);
                    }
                }
                else if (track != null)
                {
                    directional.RemoveMessage(7, track);
                }
                ChangeRelationBit(pair, OppositeRelationshipDirection(side), definition.ReverseBit, edit.Add);
            }
        }

        private static int OppositeRelationshipDirection(int side) { return side == 4 ? 5 : 4; }

        private static void VerifySentimentEdits(EditorSaveMessage pair, ulong firstId, SocialSentimentEdit[] edits)
        {
            foreach (var edit in edits)
            {
                bool present = false, hasReverseBit = false;
                if (pair != null)
                {
                    int firstSide = DirectionTo(pair, firstId);
                    int side = edit.FromFirst ? firstSide : OppositeRelationshipDirection(firstSide);
                    present = FindSentimentTrack(OptionalChild(pair, side), edit.Id) != null;
                    hasReverseBit = HasRelationBit(pair, OppositeRelationshipDirection(side), SocialSentimentCatalog.Find(edit.Id).ReverseBit);
                }
                if (present != edit.Add || hasReverseBit != edit.Add)
                    throw new InvalidDataException("저장된 관계 감정을 다시 읽은 결과가 일치하지 않습니다.");
            }
        }
    }
}
