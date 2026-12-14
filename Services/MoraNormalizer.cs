using System;
using System.Collections.Generic;
using System.Text;
using static UstxToVVPitch.Services.NotesExtractor;

namespace UstxToVVPitch.Services
{
    /// <summary>
    /// アラインメント時に表記揺れと音韻情報を分離して扱うための正規化結果。
    /// </summary>
    internal sealed class NormalizedMora
    {
        public string Text { get; init; } = "";
        public string? Vowel { get; init; }
        public string? Consonant { get; init; }
        public int? SourceNoteIndex { get; init; }
        public string SourceLyric { get; init; } = "";
        public bool IsSynthetic { get; init; }
        public int? SourceAccentPhraseIndex { get; init; }
        public int? SourceMoraIndex { get; init; }
    }

    internal sealed class MoraNormalizer
    {
        private static readonly HashSet<char> SMALL_KANA = new()
        {
            'ぁ', 'ぃ', 'ぅ', 'ぇ', 'ぉ', 'ゃ', 'ゅ', 'ょ', 'ゎ',
            'ゕ', 'ゖ', 'ァ', 'ィ', 'ゥ', 'ェ', 'ォ', 'ャ', 'ュ', 'ョ',
            'ヮ', 'ヵ', 'ヶ'
        };

        private static readonly HashSet<char> IGNORED_CHARACTERS = new()
        {
            '、', '。', '，', '．', ',', '.', '!', '?', '！', '？',
            '・', '･', '「', '」', '『', '』', '（', '）', '(', ')',
            '［', '］', '[', ']', '　', ' ', '\t', '\r', '\n'
        };

        private static readonly Dictionary<char, string> KANA_VOWELS = CreateKanaVowelMap();

        /// <summary>
        /// ノート単位の対応関係を失わないよう、各ノートの歌詞をモーラ列へ分割する。
        /// </summary>
        public List<NormalizedMora> NormalizeUstxNotes(IReadOnlyList<NoteEvent> notes)
        {
            var normalizedMoras = new List<NormalizedMora>();

            for (int noteIndex = 0; noteIndex < notes.Count; noteIndex++)
            {
                NoteEvent note = notes[noteIndex];
                string normalizedLyric = NormalizeKana(note.Lyric);
                List<string> moraTexts = SplitIntoMoras(normalizedLyric);

                foreach (string moraText in moraTexts)
                {
                    normalizedMoras.Add(new NormalizedMora
                    {
                        Text = moraText,
                        Vowel = GetVowel(moraText),
                        SourceNoteIndex = noteIndex,
                        SourceLyric = note.Lyric,
                        IsSynthetic = false
                    });
                }
            }

            return normalizedMoras;
        }

        /// <summary>
        /// VOICEVOX側では音素解析結果の母音を優先し、表記の正規化だけを行う。
        /// </summary>
        public List<NormalizedMora> NormalizeVvMoras(IReadOnlyList<MorasExtractor.Mora> moras)
        {
            var normalizedMoras = new List<NormalizedMora>();

            foreach (MorasExtractor.Mora mora in moras)
            {
                string normalizedText = NormalizeKana(mora.Text);

                normalizedMoras.Add(new NormalizedMora
                {
                    Text = normalizedText,
                    Vowel = NormalizeVowel(mora.Vowel),
                    Consonant = mora.Consonant,
                    SourceNoteIndex = null,
                    SourceLyric = mora.Text,
                    IsSynthetic = false
                });
            }

            return normalizedMoras;
        }

        /// <summary>
        /// 全角・半角やカタカナ・ひらがなの違いを吸収し、比較用のかな表記に統一する。
        /// </summary>
        public string NormalizeKana(string text)
        {
            string compatibilityNormalized = (text ?? "").Normalize(NormalizationForm.FormKC);
            string canonicalNormalized = compatibilityNormalized.Normalize(NormalizationForm.FormC);
            var builder = new StringBuilder(canonicalNormalized.Length);

            foreach (char character in canonicalNormalized)
            {
                if (char.IsWhiteSpace(character) || IGNORED_CHARACTERS.Contains(character))
                {
                    continue;
                }

                builder.Append(ToHiragana(character));
            }

            return builder.ToString().Normalize(NormalizationForm.FormC);
        }

        /// <summary>
        /// 小書き仮名を直前の仮名と結合し、拗音や外来音を一つのモーラとして扱う。
        /// </summary>
        private static List<string> SplitIntoMoras(string normalizedText)
        {
            var moras = new List<string>();

            for (int index = 0; index < normalizedText.Length; index++)
            {
                char current = normalizedText[index];

                if (SMALL_KANA.Contains(current) && moras.Count > 0)
                {
                    moras[moras.Count - 1] += current;
                    continue;
                }

                moras.Add(current.ToString());
            }

            return moras;
        }

        /// <summary>
        /// モーラ末尾の仮名から母音を得て、VOICEVOXの母音表記と比較できる形式にする。
        /// </summary>
        private static string? GetVowel(string moraText)
        {
            if (string.IsNullOrEmpty(moraText))
            {
                return null;
            }

            char finalCharacter = moraText[moraText.Length - 1];

            if (finalCharacter == 'ん' || finalCharacter == 'っ' || finalCharacter == 'ー')
            {
                return null;
            }

            return KANA_VOWELS.TryGetValue(finalCharacter, out string? vowel)
                ? vowel
                : null;
        }

        /// <summary>
        /// VOICEVOXの母音値を小文字の音素表記に統一する。
        /// </summary>
        private static string? NormalizeVowel(string? vowel)
        {
            if (string.IsNullOrWhiteSpace(vowel))
            {
                return null;
            }

            return vowel.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// カタカナ入力も同じモーラ分割規則で処理できるよう、ひらがなへ変換する。
        /// </summary>
        private static char ToHiragana(char character)
        {
            if (character >= 'ァ' && character <= 'ヶ')
            {
                return (char)(character - 'ァ' + 'ぁ');
            }

            return character;
        }

        /// <summary>
        /// 清音・濁音・半濁音の各行を母音へ対応付け、個別の例外処理を減らす。
        /// </summary>
        private static Dictionary<char, string> CreateKanaVowelMap()
        {
            var vowelMap = new Dictionary<char, string>();
            AddVowelRow(vowelMap, "あかさたなはまやらわがざだばぱ", "a");
            AddVowelRow(vowelMap, "いきしちにひみりゐぎじぢびぴ", "i");
            AddVowelRow(vowelMap, "うくすつぬふむゆるゔぐずづぶぷ", "u");
            AddVowelRow(vowelMap, "えけせてねへめれゑげぜでべぺ", "e");
            AddVowelRow(vowelMap, "おこそとのほもよろをごぞどぼぽ", "o");

            vowelMap['ぁ'] = "a";
            vowelMap['ゃ'] = "a";
            vowelMap['ゎ'] = "a";
            vowelMap['ゕ'] = "a";
            vowelMap['ぃ'] = "i";
            vowelMap['ぅ'] = "u";
            vowelMap['ゅ'] = "u";
            vowelMap['ぇ'] = "e";
            vowelMap['ゖ'] = "e";
            vowelMap['ぉ'] = "o";
            vowelMap['ょ'] = "o";

            return vowelMap;
        }

        private static void AddVowelRow(
            Dictionary<char, string> vowelMap,
            string kanaCharacters,
            string vowel)
        {
            foreach (char kana in kanaCharacters)
            {
                vowelMap[kana] = vowel;
            }
        }
    }
}
