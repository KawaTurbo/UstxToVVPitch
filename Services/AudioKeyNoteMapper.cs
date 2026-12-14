using System;
using System.Collections.Generic;
using System.Text;
using static UstxToVVPitch.Services.NotesExtractor;

namespace UstxToVVPitch.Services
{
    /// <summary>
    /// audioKeyの歌詞とUSTXノート列の照合結果を保持する。
    /// </summary>
    internal sealed class AudioKeyNoteMatch
    {
        public string AudioKey { get; init; } = "";
        public string Text { get; init; } = "";
        public string NormalizedText { get; init; } = "";
        public List<NoteRangeCandidate> Candidates { get; init; } = new();

        public bool IsUnique => Candidates.Count == 1;
        public bool IsNotFound => Candidates.Count == 0;
    }

    /// <summary>
    /// 一つの歌詞照合候補に対応する、USTXノート列上の範囲を保持する。
    /// EndNoteIndexExclusiveは終端を含まないインデックス。
    /// </summary>
    internal sealed class NoteRangeCandidate
    {
        public int StartNoteIndex { get; init; }
        public int EndNoteIndexExclusive { get; init; }
        public int StartTick { get; init; }
        public int EndTick { get; init; }
    }

    internal sealed class AudioKeyNoteMapper
    {
        private readonly MoraNormalizer moraNormalizer = new();

        /// <summary>
        /// audioItem.textの全出現位置を検索し、曖昧な候補を捨てずに返す。
        /// </summary>
        public List<AudioKeyNoteMatch> MapAudioKeysToNotes(
            IReadOnlyList<AudioItemText> audioItems,
            IReadOnlyList<NoteEvent> notes)
        {
            ArgumentNullException.ThrowIfNull(audioItems);
            ArgumentNullException.ThrowIfNull(notes);

            (string noteText, List<int> noteIndicesByCharacter) = BuildNoteText(notes);
            var matches = new List<AudioKeyNoteMatch>();

            foreach (AudioItemText audioItem in audioItems)
            {
                string normalizedText = NormalizeForMatching(audioItem.Text);
                List<NoteRangeCandidate> candidates = FindCandidates(
                    normalizedText,
                    noteText,
                    noteIndicesByCharacter,
                    notes);

                matches.Add(new AudioKeyNoteMatch
                {
                    AudioKey = audioItem.AudioKey,
                    Text = audioItem.Text,
                    NormalizedText = normalizedText,
                    Candidates = candidates
                });
            }

            return matches;
        }

        /// <summary>
        /// ノートごとの歌詞を連結し、各文字がどのノートに由来するかを記録する。
        /// </summary>
        private (string Text, List<int> NoteIndicesByCharacter) BuildNoteText(
            IReadOnlyList<NoteEvent> notes)
        {
            var textBuilder = new StringBuilder();
            var noteIndicesByCharacter = new List<int>();

            for (int noteIndex = 0; noteIndex < notes.Count; noteIndex++)
            {
                string normalizedLyric = NormalizeForMatching(notes[noteIndex].Lyric);
                textBuilder.Append(normalizedLyric);

                for (int characterIndex = 0;
                     characterIndex < normalizedLyric.Length;
                     characterIndex++)
                {
                    noteIndicesByCharacter.Add(noteIndex);
                }
            }

            return (textBuilder.ToString(), noteIndicesByCharacter);
        }

        /// <summary>
        /// 長音記号・促音・USTXの休符相当文字を照合対象から外し、表記差だけを吸収する。
        /// </summary>
        private string NormalizeForMatching(string text)
        {
            string normalizedKana = moraNormalizer.NormalizeKana(text);
            var builder = new StringBuilder(normalizedKana.Length);

            foreach (char character in normalizedKana)
            {
                if (character == 'ー' || character == 'っ' || character == '+')
                {
                    continue;
                }

                builder.Append(character);
            }

            return builder.ToString();
        }

        /// <summary>
        /// 文字列の全出現位置をノート範囲へ変換し、重複候補も保持する。
        /// </summary>
        private static List<NoteRangeCandidate> FindCandidates(
            string targetText,
            string noteText,
            IReadOnlyList<int> noteIndicesByCharacter,
            IReadOnlyList<NoteEvent> notes)
        {
            var candidates = new List<NoteRangeCandidate>();

            if (string.IsNullOrEmpty(targetText) || string.IsNullOrEmpty(noteText))
            {
                return candidates;
            }

            int searchIndex = 0;

            while (searchIndex <= noteText.Length - targetText.Length)
            {
                int characterIndex = noteText.IndexOf(
                    targetText,
                    searchIndex,
                    StringComparison.Ordinal);

                if (characterIndex < 0)
                {
                    break;
                }

                int startNoteIndex = noteIndicesByCharacter[characterIndex];
                int endNoteIndex = noteIndicesByCharacter[
                    characterIndex + targetText.Length - 1];
                int endNoteIndexExclusive = endNoteIndex + 1;

                candidates.Add(new NoteRangeCandidate
                {
                    StartNoteIndex = startNoteIndex,
                    EndNoteIndexExclusive = endNoteIndexExclusive,
                    StartTick = notes[startNoteIndex].StartTick,
                    EndTick = notes[endNoteIndex].EndTick
                });

                // 同じ文字列が重なって出現する場合も検出する。
                searchIndex = characterIndex + 1;
            }

            return candidates;
        }
    }
}
