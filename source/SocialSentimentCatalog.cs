using System;
using System.Collections.Generic;
using System.Linq;

namespace SimsTrayPlanner
{
    internal sealed class SocialSentimentOption
    {
        internal readonly ulong Id, ReverseBit;
        internal readonly string Korean, English;

        internal SocialSentimentOption(ulong id, ulong reverseBit, string korean, string english)
        {
            Id = id;
            ReverseBit = reverseBit;
            Korean = korean;
            English = english;
        }

        public override string ToString() { return EditorLocale.Text(Korean, English); }
    }

    internal static class SocialSentimentCatalog
    {
        // Installed game's SentimentTrack and RelationshipBit SimData and Korean string tables.
        // A definition is listed only when its companion relationship bit is identifiable.
        internal static readonly IReadOnlyList<SocialSentimentOption> Options = Array.AsReadOnly(new[] {
            new SocialSentimentOption(480320, 480321, "불륜 관계", "Affair"),
            new SocialSentimentOption(472034, 472032, "의붓 친척과의 로맨스", "Step-relative Romance"),
            new SocialSentimentOption(472033, 472031, "사돈과의 로맨스", "In-law Romance"),
            new SocialSentimentOption(427210, 427211, "도둑과 맞섬", "Confronted a Burglar"),
            new SocialSentimentOption(312709, 312708, "되찾은 신뢰", "Trust Regained"),
            new SocialSentimentOption(312647, 312648, "두 번째 기회", "Second Chance"),
            new SocialSentimentOption(262316, 262317, "요리 공동체", "Cooking Together"),
            new SocialSentimentOption(247951, 246536, "부정한 행동으로 배신 당함", "Betrayed by Cheating"),
            new SocialSentimentOption(247966, 246638, "실연으로 인한 상심", "Heartbroken"),
            new SocialSentimentOption(247967, 246642, "슬퍼함", "Saddened"),
            new SocialSentimentOption(247964, 246644, "상처 받음", "Hurt"),
            new SocialSentimentOption(247965, 246640, "거절 때문에 낙담함", "Dejected About Rejection"),
            new SocialSentimentOption(247962, 246633, "망한 파티 때문에 창피함", "Embarrassed About a Bad Party"),
            new SocialSentimentOption(247963, 246630, "죄책감", "Guilty"),
            new SocialSentimentOption(247960, 246623, "취소된 결혼에 격분함", "Furious About a Cancelled Wedding"),
            new SocialSentimentOption(247961, 246631, "나쁜 데이트 후에 어색해짐", "Awkward After a Bad Date"),
            new SocialSentimentOption(247958, 246622, "바람 피운 것에 격노함", "Furious About Cheating"),
            new SocialSentimentOption(247959, 239980, "격노함", "Furious"),
            new SocialSentimentOption(247956, 246597, "싸움 후의 앙심", "Bitter After a Fight"),
            new SocialSentimentOption(247954, 246538, "이별에 대한 쓰라림", "Bitter About Breakup"),
            new SocialSentimentOption(247955, 246539, "이혼에 대한 원망", "Resentful About Divorce"),
            new SocialSentimentOption(247952, 239982, "견딜 수 없는 원한", "Festering Grudge"),
            new SocialSentimentOption(247953, 246637, "깊이 상처 받음", "Deeply Wounded"),
            new SocialSentimentOption(247982, 246613, "깊은 사랑에 빠짐", "Deeply in Love"),
            new SocialSentimentOption(247980, 246603, "좋은 시간을 보낸 후의 친밀감", "Closer From Quality Time"),
            new SocialSentimentOption(247978, 246647, "아슬아슬한 위기 후의 친밀감", "Closer After a Close Call"),
            new SocialSentimentOption(247979, 246606, "즐거운 파티 후의 친밀감", "Closer After a Fun Party"),
            new SocialSentimentOption(247976, 246610, "마음을 열고 환영", "Welcoming with Open Arms"),
            new SocialSentimentOption(247977, 246604, "행복한 기억 때문에 더 친근해짐", "Closer From Happy Memories"),
            new SocialSentimentOption(247974, 239984, "깊은 유대감", "Deeply Connected"),
            new SocialSentimentOption(247972, 246535, "감명 받음", "Impressed"),
            new SocialSentimentOption(247971, 246530, "좋아함", "Adoring"),
            new SocialSentimentOption(247969, 246646, "생명을 구한 영웅에게 경외심 느낌", "Awe of a Lifesaving Hero"),
            new SocialSentimentOption(247984, 239988, "홀딱 반함", "Smitten"),
            new SocialSentimentOption(273846, 273845, "친절한 조언", "Friendly Advice"),
            new SocialSentimentOption(274199, 274200, "형제자매의 시샘", "Sibling Jealousy"),
            new SocialSentimentOption(274112, 274113, "완전한 기쁨", "Pure Joy"),
            new SocialSentimentOption(273924, 273923, "상실의 시간에 함께하는 친구들", "Friends in a Time of Loss"),
            new SocialSentimentOption(496499, 496500, "저주에 대해 분노하기", "Furious About a Curse"),
            new SocialSentimentOption(252848, 252845, "산악 마스터 영감", "Inspired by a Mountain Master"),
            new SocialSentimentOption(252686, 252687, "친구와 가까워짐", "Closer to a Friend"),
            new SocialSentimentOption(252684, 252685, "전골 요리를 먹어 가까워짐", "Closer Over Hot Pot"),
            new SocialSentimentOption(252679, 252680, "함께 휴식하는 훈훈한 시간", "Warm Moments Together"),
            new SocialSentimentOption(252698, 252692, "소원해진 관계", "Growing Apart"),
            new SocialSentimentOption(252699, 252693, "일 중독자에게 방치 당함", "Neglected by a Workaholic"),
            new SocialSentimentOption(252696, 252690, "아무리 높은 산도 이 사랑을 막을 수 없어", "No Mountain High Enough for This Love"),
            new SocialSentimentOption(252697, 252691, "실패한 우정", "Failed Friendship"),
            new SocialSentimentOption(252694, 252688, "산에서 보낸 시간에서 매혹되다", "Enchanted in the Mountains"),
            new SocialSentimentOption(252695, 252689, "겨울 원더랜드에서 깊은 사랑에 빠짐", "Deeply in Love in a Winter Wonderland"),
            new SocialSentimentOption(252566, 252567, "눈 속의 즐거움", "Fun in the Snow"),
            new SocialSentimentOption(252427, 252426, "눈 속에서 보낸 휴가의 추억", "Snowy Vacation Memories"),
            new SocialSentimentOption(252424, 252422, "정반대의 끌림", "Opposites Attract"),
            new SocialSentimentOption(252425, 252423, "원만하게 양립할 수 있는 라이프스타일", "Compatible Lifestyles"),
            new SocialSentimentOption(250364, 250363, "산행에 대한 원망", "Resentful About a Hike"),
            new SocialSentimentOption(250365, 250366, "산행으로 인한 일체감", "Bonded on a Hike"),
            new SocialSentimentOption(249899, 249898, "장엄한 등반에서 생긴 유대감", "Bonded on an Epic Climb"),
            new SocialSentimentOption(253193, 253194, "눈 축제에서 함께 즐김 · 놀이", "Played Together at the Snow Festival"),
            new SocialSentimentOption(253184, 253185, "빛 축제에서의 첫 키스", "First Kiss at the Festival of Light"),
            new SocialSentimentOption(253210, 253211, "빛 축제에서 무시당함", "Ignored at the Festival of Light"),
            new SocialSentimentOption(253208, 253207, "눈 축제에서 함께 즐김 · 파티", "Partied Together at the Snow Festival"),
            new SocialSentimentOption(253228, 253227, "어린이 축제에서 축복을 받지 못함", "Unblessed at the Festival of Youth"),
            new SocialSentimentOption(253256, 253253, "빛 축제에서 함께 소원을 빔", "Made a Wish Together at the Festival of Light"),
            new SocialSentimentOption(253255, 253254, "즐거운 어린이 축제", "Joyful Festival of Youth"),
            new SocialSentimentOption(263704, 263707, "넌 동물이야!", "You Are an Animal!"),
            new SocialSentimentOption(263705, 263706, "동물이 아니라 친구예요", "A Friend, Not Livestock"),
            new SocialSentimentOption(264464, 264465, "야단 맞은 후에 토라짐", "Sulking After a Scolding"),
            new SocialSentimentOption(264953, 264954, "헨포드에 대해 마음을 터놓은 후에 친근해짐", "Closer After Confiding About Henford"),
            new SocialSentimentOption(266362, 266363, "도움을 준 후 친근감 느낌", "Closer After Helping Out"),
            new SocialSentimentOption(268426, 268427, "뇌물을 주려다가 실패해서 죄의식을 느낌", "Guilty About a Failed Bribe"),
            new SocialSentimentOption(268492, 268491, "폐허에서의 로맨스", "Romance at the Ruins"),
            new SocialSentimentOption(268414, 268415, "뇌물을 주려다가 실패해서 화가 남", "Angry About a Failed Bribe"),
            new SocialSentimentOption(260810, 260815, "소풍으로 끈끈해진 유대", "Bonded Over a Picnic"),
            new SocialSentimentOption(260806, 260816, "잼처럼 소중한 선물", "Treasured Preserves"),
            new SocialSentimentOption(283874, 283871, "신뢰", "Trusting"),
            new SocialSentimentOption(283873, 283870, "의심스러움", "Suspicious"),
            new SocialSentimentOption(283049, 283050, "오래 남을 추억", "A Lasting Memory"),
            new SocialSentimentOption(283046, 283047, "실망스러운 모험", "Disappointing Adventure"),
            new SocialSentimentOption(286011, 286015, "유대의 순간", "Bonding Moment"),
            new SocialSentimentOption(286650, 282637, "함께 프롬을 건너뛰어서 가까워짐", "Closer From Skipping Prom Together"),
            new SocialSentimentOption(286648, 282639, "깨진 프롬 약속 때문에 씁쓸함", "Bitter About a Broken Prom Promise"),
            new SocialSentimentOption(287869, 282640, "프롬 신청을 받지 못해서 분함", "Bitter About No Prom Invitation"),
            new SocialSentimentOption(288316, 287902, "프롬 약속을 깬 일로 죄의식을 느낌", "Guilty About Breaking a Prom Pact"),
            new SocialSentimentOption(272837, 272840, "짝사랑", "Crush"),
            new SocialSentimentOption(273245, 273246, "그들이 나를 응원한다는 걸 알아요", "I Know They Have My Back"),
            new SocialSentimentOption(273243, 273242, "좋은 첫인상", "Good First Impression"),
            new SocialSentimentOption(273070, 273068, "이해해주는 심", "A Sim Who Understands"),
            new SocialSentimentOption(273079, 273067, "콩깍지 속의 완두콩 두 알", "Two Peas in a Pod"),
            new SocialSentimentOption(271952, 271953, "요가에 대해 씁쓸해 하기", "Bitter About Yoga"),
            new SocialSentimentOption(290597, 290598, "유혹의 달빛 키스", "A Full Moon Kiss"),
            new SocialSentimentOption(290479, 290476, "무리 멤버에게 상처 받음", "Hurt by a Packmate"),
            new SocialSentimentOption(290482, 290478, "따뜻한 늑대애", "Wolfy Warmth"),
            new SocialSentimentOption(290480, 290477, "무리를 떠난 것에 대한 부끄러움", "Ashamed of Leaving the Pack"),
            new SocialSentimentOption(290481, 290475, "맹렬한 무리 경쟁", "Fierce Pack Rivalry"),
            new SocialSentimentOption(288809, 288810, "물려서 생긴 유대감", "Bonded by the Bite"),
            new SocialSentimentOption(290938, 290940, "문우드 협동체에 대한 원한", "Grudge Against the Moonwood Collective"),
            new SocialSentimentOption(290939, 290941, "와일드팡 무리에 대한 원한", "Grudge Against the Wildfangs"),
            new SocialSentimentOption(293550, 293551, "결혼할 운명", "Fated to Marry"),
            new SocialSentimentOption(288510, 288509, "크고 슬픈 늑대", "Big Sad Wolf"),
        });
        private static readonly Dictionary<ulong, SocialSentimentOption> ById = Options.ToDictionary(option => option.Id);

        internal static SocialSentimentOption Find(ulong id)
        {
            SocialSentimentOption result;
            return ById.TryGetValue(id, out result) ? result : null;
        }
    }
}
