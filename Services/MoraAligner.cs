using System;
using System.Collections.Generic;
using System.Linq;

namespace UstxToVVPitch.Services
{
    internal enum MoraAlignmentOperation
    {
        Match,
        Substitute,
        MissingVoicevoxMora,
        ExtraVoicevoxMora,
        LongVowelExtension
    }

    internal sealed class MoraAlignmentStep
    {
        public int? UstxMoraIndex { get; init; }
        public int? VoicevoxMoraIndex { get; init; }
        public int? VoicevoxAccentPhraseIndex { get; init; }
        public int? VoicevoxMoraIndexInAccentPhrase { get; init; }
        public int? UstxNoteIndex { get; init; }
        public string? UstxMoraText { get; init; }
        public string? VoicevoxMoraText { get; init; }
        public MoraAlignmentOperation Operation { get; init; }
        public double Cost { get; init; }
        public double CumulativeCost { get; init; }
    }

    internal sealed class MoraAlignmentResult
    {
        public string AudioKey { get; init; } = "";
        public int CandidateIndex { get; init; }
        public int StartTick { get; init; }
        public int EndTick { get; init; }
        public double TotalCost { get; init; }
        public int UstxMoraCount { get; init; }
        public int VoicevoxMoraCount { get; init; }
        public List<MoraAlignmentStep> Steps { get; init; } = new();
    }

    internal sealed class MoraAligner
    {
        private const double INSERT_DELETE_COST = 1.0;
        private const double SAME_VOWEL_COST = 0.25;
        private const double DIFFERENT_VOWEL_COST = 1.35;
        private const double LONG_VOWEL_EXTENSION_COST = 0.15;

        private readonly MoraNormalizer moraNormalizer = new();

        /// <summary>
        /// AudioItem内のアクセント句順を維持してモーラを平坦化し、歌詞範囲候補ごとに照合する。
        /// PauseMoraは歌詞モーラではないため編集距離には含めず、元データ側に保持する。
        /// </summary>
        public List<MoraAlignmentResult> AlignAudioKey(
            AudioKeyNoteMatch noteMatch,
            MorasExtractor.AudioItem audioItem,
            IReadOnlyList<NotesExtractor.NoteEvent> notes)
        {
            ArgumentNullException.ThrowIfNull(noteMatch);
            ArgumentNullException.ThrowIfNull(audioItem);
            ArgumentNullException.ThrowIfNull(notes);

            if (!string.Equals(noteMatch.AudioKey, audioItem.AudioKey, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "照合対象のAudioKeyとAudioItem.AudioKeyが一致しません。",
                    nameof(audioItem));
            }

            List<NormalizedMora> normalizedVoicevoxMoras =
                NormalizeVoicevoxMoras(audioItem);
            var results = new List<MoraAlignmentResult>();

            for (int candidateIndex = 0;
                 candidateIndex < noteMatch.Candidates.Count;
                 candidateIndex++)
            {
                NoteRangeCandidate candidate = noteMatch.Candidates[candidateIndex];
                List<NormalizedMora> normalizedUstxMoras =
                    moraNormalizer.NormalizeUstxNotes(
                        notes.Skip(candidate.StartNoteIndex)
                            .Take(candidate.EndNoteIndexExclusive - candidate.StartNoteIndex)
                            .ToList());

                results.Add(AlignSequences(
                    noteMatch.AudioKey,
                    candidateIndex,
                    candidate,
                    normalizedUstxMoras,
                    normalizedVoicevoxMoras));
            }

            return results.OrderBy(result => result.TotalCost).ToList();
        }

        /// <summary>
        /// AudioItemをAudioKeyで引き当て、発話単位で独立したアラインメント結果を返す。
        /// </summary>
        public Dictionary<string, List<MoraAlignmentResult>> AlignAudioKeys(
            IReadOnlyList<AudioKeyNoteMatch> noteMatches,
            IReadOnlyList<MorasExtractor.AudioItem> audioItems,
            IReadOnlyList<NotesExtractor.NoteEvent> notes)
        {
            ArgumentNullException.ThrowIfNull(noteMatches);
            ArgumentNullException.ThrowIfNull(audioItems);
            ArgumentNullException.ThrowIfNull(notes);

            Dictionary<string, MorasExtractor.AudioItem> audioItemsByKey =
                audioItems.ToDictionary(item => item.AudioKey, StringComparer.Ordinal);
            var resultsByAudioKey = new Dictionary<string, List<MoraAlignmentResult>>();

            foreach (AudioKeyNoteMatch noteMatch in noteMatches)
            {
                if (!audioItemsByKey.TryGetValue(
                    noteMatch.AudioKey,
                    out MorasExtractor.AudioItem? audioItem))
                {
                    throw new KeyNotFoundException(
                        $"VOICEVOXのAudioItemが見つかりません: {noteMatch.AudioKey}");
                }

                resultsByAudioKey.Add(
                    noteMatch.AudioKey,
                    AlignAudioKey(noteMatch, audioItem, notes));
            }

            return resultsByAudioKey;
        }

        /// <summary>
        /// アクセント句内の位置を後段で参照できるよう、平坦化時に元の句番号と句内番号を記録する。
        /// </summary>
        private List<NormalizedMora> NormalizeVoicevoxMoras(
            MorasExtractor.AudioItem audioItem)
        {
            var normalizedMoras = new List<NormalizedMora>();

            for (int accentPhraseIndex = 0;
                 accentPhraseIndex < audioItem.AccentPhrases.Count;
                 accentPhraseIndex++)
            {
                MorasExtractor.AccentPhrase accentPhrase =
                    audioItem.AccentPhrases[accentPhraseIndex];

                for (int moraIndex = 0;
                     moraIndex < accentPhrase.Moras.Count;
                     moraIndex++)
                {
                    MorasExtractor.Mora sourceMora = accentPhrase.Moras[moraIndex];
                    NormalizedMora normalized = moraNormalizer
                        .NormalizeVvMoras(new[] { sourceMora })[0];

                    normalizedMoras.Add(new NormalizedMora
                    {
                        Text = normalized.Text,
                        Vowel = normalized.Vowel,
                        Consonant = normalized.Consonant,
                        SourceNoteIndex = null,
                        SourceLyric = normalized.SourceLyric,
                        IsSynthetic = false,
                        SourceAccentPhraseIndex = accentPhraseIndex,
                        SourceMoraIndex = moraIndex
                    });
                }
            }

            return normalizedMoras;
        }

        /// <summary>
        /// 挿入・削除・置換に加え、直前モーラの母音を延長するVOICEVOXモーラを低コストで扱う。
        /// </summary>
        private static MoraAlignmentResult AlignSequences(
            string audioKey,
            int candidateIndex,
            NoteRangeCandidate candidate,
            IReadOnlyList<NormalizedMora> ustxMoras,
            IReadOnlyList<NormalizedMora> voicevoxMoras)
        {
            int ustxCount = ustxMoras.Count;
            int voicevoxCount = voicevoxMoras.Count;
            var costs = new double[ustxCount + 1, voicevoxCount + 1];
            var back = new BackPointer?[ustxCount + 1, voicevoxCount + 1];

            for (int i = 0; i <= ustxCount; i++)
            {
                for (int j = 0; j <= voicevoxCount; j++)
                {
                    costs[i, j] = double.PositiveInfinity;
                }
            }

            costs[0, 0] = 0.0;

            for (int i = 0; i <= ustxCount; i++)
            {
                for (int j = 0; j <= voicevoxCount; j++)
                {
                    double currentCost = costs[i, j];
                    if (double.IsPositiveInfinity(currentCost))
                    {
                        continue;
                    }


                    if (i < ustxCount && j < voicevoxCount)
                    {
                        bool isPlusContinuationMatch = IsPlusContinuationMatch(
                            ustxMoras,
                            voicevoxMoras,
                            back,
                            i,
                            j);

                        // 「+」は、直前の通常ノートの母音延長が一つ処理された後の
                        // 独立母音モーラにだけ対応させる。
                        // これにより「わ → ワ・ア」「+ → ア」の順序を維持する。
                        if (ustxMoras[i].Text != "+" || isPlusContinuationMatch)
                        {
                            double pairCost = isPlusContinuationMatch
                                ? 0.0
                                : GetPairCost(ustxMoras[i], voicevoxMoras[j]);

                            UpdateCell(
                                costs,
                                back,
                                i + 1,
                                j + 1,
                                currentCost + pairCost,
                                new BackPointer(
                                    i,
                                    j,
                                    pairCost,
                                    pairCost == 0.0
                                        ? MoraAlignmentOperation.Match
                                        : MoraAlignmentOperation.Substitute));
                        }
                    }


                    if (i < ustxCount)
                    {
                        UpdateCell(costs, back, i + 1, j,
                            currentCost + INSERT_DELETE_COST,
                            new BackPointer(i, j, INSERT_DELETE_COST,
                                MoraAlignmentOperation.MissingVoicevoxMora));
                    }

                    if (j < voicevoxCount)
                    {
                        bool previousMoraWasMapped = j > 0 &&
                            back[i, j]?.Operation is
                                MoraAlignmentOperation.Match or
                                MoraAlignmentOperation.Substitute or
                                MoraAlignmentOperation.LongVowelExtension;
                        bool isLongVowelExtension = previousMoraWasMapped &&
                            IsLongVowelExtension(voicevoxMoras, j);
                        double insertionCost = isLongVowelExtension
                            ? LONG_VOWEL_EXTENSION_COST
                            : INSERT_DELETE_COST;
                        MoraAlignmentOperation operation = isLongVowelExtension
                            ? MoraAlignmentOperation.LongVowelExtension
                            : MoraAlignmentOperation.ExtraVoicevoxMora;

                        UpdateCell(costs, back, i, j + 1,
                            currentCost + insertionCost,
                            new BackPointer(i, j, insertionCost, operation));
                    }
                }
            }

            List<MoraAlignmentStep> steps = Backtrack(
                back, costs, ustxMoras, voicevoxMoras, candidate.StartNoteIndex);

            return new MoraAlignmentResult
            {
                AudioKey = audioKey,
                CandidateIndex = candidateIndex,
                StartTick = candidate.StartTick,
                EndTick = candidate.EndTick,
                TotalCost = costs[ustxCount, voicevoxCount],
                UstxMoraCount = ustxCount,
                VoicevoxMoraCount = voicevoxCount,
                Steps = steps
            };
        }


        /// <summary>
        /// 「+」を直前の通常ノートの母音延長の後にある独立母音へ対応させる。
        /// 先行するノートのピッチをVOICEVOX側の複数モーラに割り当てた後でなければ、
        /// 「+」を消費しないようにする。
        /// </summary>
        private static bool IsPlusContinuationMatch(
            IReadOnlyList<NormalizedMora> ustxMoras,
            IReadOnlyList<NormalizedMora> voicevoxMoras,
            BackPointer?[,] back,
            int ustxIndex,
            int voicevoxIndex)
        {
            if (ustxIndex <= 0 || voicevoxIndex <= 0)
            {
                return false;
            }

            NormalizedMora currentUstxMora = ustxMoras[ustxIndex];
            NormalizedMora previousUstxMora = ustxMoras[ustxIndex - 1];

            NormalizedMora currentVoicevoxMora = voicevoxMoras[voicevoxIndex];
            NormalizedMora previousVoicevoxMora = voicevoxMoras[voicevoxIndex - 1];

            bool previousVoicevoxMoraWasExtension =
                back[ustxIndex, voicevoxIndex]?.Operation ==
                MoraAlignmentOperation.LongVowelExtension;

            bool belongsToDifferentUstxNotes =
                previousUstxMora.SourceNoteIndex.HasValue &&
                currentUstxMora.SourceNoteIndex.HasValue &&
                previousUstxMora.SourceNoteIndex.Value !=
                currentUstxMora.SourceNoteIndex.Value;

            bool isIndependentVowel =
                currentVoicevoxMora.Text.Length == 1 &&
                "あいうえお".Contains(currentVoicevoxMora.Text[0]);

            bool hasSameVowel =
                previousUstxMora.Vowel != null &&
                currentVoicevoxMora.Vowel != null &&
                previousVoicevoxMora.Vowel != null &&
                string.Equals(
                    previousUstxMora.Vowel,
                    currentVoicevoxMora.Vowel,
                    StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    previousVoicevoxMora.Vowel,
                    currentVoicevoxMora.Vowel,
                    StringComparison.OrdinalIgnoreCase);

            return currentUstxMora.Text == "+" &&
                belongsToDifferentUstxNotes &&
                previousVoicevoxMoraWasExtension &&
                isIndependentVowel &&
                hasSameVowel;
        }


        /// <summary>
        /// 完全一致を最優先し、表記が異なる場合も母音の一致を部分的な音韻情報として利用する。
        /// </summary>
        private static double GetPairCost(
            NormalizedMora ustxMora,
            NormalizedMora voicevoxMora)
        {
            if (string.Equals(ustxMora.Text, voicevoxMora.Text,
                StringComparison.Ordinal))
            {
                return 0.0;
            }

            if (ustxMora.Vowel != null && voicevoxMora.Vowel != null &&
                string.Equals(ustxMora.Vowel, voicevoxMora.Vowel,
                    StringComparison.OrdinalIgnoreCase))
            {
                return SAME_VOWEL_COST;
            }

            return DIFFERENT_VOWEL_COST;
        }


        /// <summary>
        /// 独立した母音モーラ、または撥音「ん」が直前のVOICEVOXモーラと同じ音韻なら、
        /// 直前のUSTXノートを延長するモーラとして扱う。
        /// </summary>
        private static bool IsLongVowelExtension(
            IReadOnlyList<NormalizedMora> voicevoxMoras,
            int voicevoxIndex)
        {
            if (voicevoxIndex <= 0 || voicevoxIndex >= voicevoxMoras.Count)
            {
                return false;
            }

            NormalizedMora current = voicevoxMoras[voicevoxIndex];
            NormalizedMora previous = voicevoxMoras[voicevoxIndex - 1];

            const string VOWEL_KANA = "あいうえお";

            bool isIndependentVowel =
                current.Text.Length == 1 &&
                VOWEL_KANA.Contains(current.Text[0]);

            bool isRepeatedNasal =
                current.Text == "ん" &&
                previous.Text == "ん";

            bool hasSameVowel =
                current.Vowel != null &&
                previous.Vowel != null &&
                string.Equals(
                    current.Vowel,
                    previous.Vowel,
                    StringComparison.OrdinalIgnoreCase);

            return current.SourceAccentPhraseIndex == previous.SourceAccentPhraseIndex &&
                (isIndependentVowel || isRepeatedNasal) &&
                hasSameVowel;
        }

        /// <summary>
        /// より低コストの経路だけを保持し、同コスト時は先に登録された経路を安定して採用する。
        /// </summary>
        private static void UpdateCell(
            double[,] costs,
            BackPointer?[,] back,
            int targetI,
            int targetJ,
            double candidateCost,
            BackPointer pointer)
        {
            if (candidateCost < costs[targetI, targetJ])
            {
                costs[targetI, targetJ] = candidateCost;
                back[targetI, targetJ] = pointer;
            }
        }

        /// <summary>
        /// 最小コスト経路を操作列へ戻し、各操作の局所コストと累積コストを記録する。
        /// </summary>
        private static List<MoraAlignmentStep> Backtrack(
            BackPointer?[,] back,
            double[,] costs,
            IReadOnlyList<NormalizedMora> ustxMoras,
            IReadOnlyList<NormalizedMora> voicevoxMoras,
            int startNoteIndex)
        {
            int i = ustxMoras.Count;
            int j = voicevoxMoras.Count;
            var reversed = new List<MoraAlignmentStep>();

            while (i > 0 || j > 0)
            {
                BackPointer pointer = back[i, j]
                    ?? throw new InvalidOperationException("アラインメント経路を復元できません。");

                int? ustxIndex = pointer.Operation switch
                {
                    MoraAlignmentOperation.Match or MoraAlignmentOperation.Substitute
                        => i - 1,
                    MoraAlignmentOperation.MissingVoicevoxMora => i - 1,
                    _ => null
                };

                int? voicevoxIndex = pointer.Operation switch
                {
                    MoraAlignmentOperation.Match or MoraAlignmentOperation.Substitute or
                    MoraAlignmentOperation.ExtraVoicevoxMora or
                    MoraAlignmentOperation.LongVowelExtension => j - 1,
                    _ => null
                };

                NormalizedMora? ustxMora = ustxIndex.HasValue
                    ? ustxMoras[ustxIndex.Value]
                    : null;
                NormalizedMora? voicevoxMora = voicevoxIndex.HasValue
                    ? voicevoxMoras[voicevoxIndex.Value]
                    : null;

                reversed.Add(new MoraAlignmentStep
                {
                    UstxMoraIndex = ustxIndex,
                    VoicevoxMoraIndex = voicevoxIndex,
                    VoicevoxAccentPhraseIndex = voicevoxMora?.SourceAccentPhraseIndex,
                    VoicevoxMoraIndexInAccentPhrase = voicevoxMora?.SourceMoraIndex,
                    UstxNoteIndex = ustxMora?.SourceNoteIndex is int localNoteIndex
                        ? startNoteIndex + localNoteIndex
                        : null,
                    UstxMoraText = ustxMora?.Text,
                    VoicevoxMoraText = voicevoxMora?.Text,
                    Operation = pointer.Operation,
                    Cost = pointer.Cost,
                    CumulativeCost = costs[i, j]
                });

                i = pointer.PreviousI;
                j = pointer.PreviousJ;
            }

            reversed.Reverse();

            int? previousMappedUstxIndex = null;
            for (int stepIndex = 0; stepIndex < reversed.Count; stepIndex++)
            {
                MoraAlignmentStep step = reversed[stepIndex];
                if (step.Operation == MoraAlignmentOperation.LongVowelExtension)
                {
                    int? mappedNoteIndex = previousMappedUstxIndex.HasValue
                        ? ustxMoras[previousMappedUstxIndex.Value].SourceNoteIndex is int localNoteIndex
                            ? startNoteIndex + localNoteIndex
                            : null
                        : null;

                    reversed[stepIndex] = new MoraAlignmentStep
                    {
                        UstxMoraIndex = previousMappedUstxIndex,
                        VoicevoxMoraIndex = step.VoicevoxMoraIndex,
                        VoicevoxAccentPhraseIndex = step.VoicevoxAccentPhraseIndex,
                        VoicevoxMoraIndexInAccentPhrase = step.VoicevoxMoraIndexInAccentPhrase,
                        UstxNoteIndex = mappedNoteIndex,
                        UstxMoraText = previousMappedUstxIndex.HasValue
                            ? ustxMoras[previousMappedUstxIndex.Value].Text
                            : null,
                        VoicevoxMoraText = step.VoicevoxMoraText,
                        Operation = step.Operation,
                        Cost = step.Cost,
                        CumulativeCost = step.CumulativeCost
                    };
                }
                else if ((step.Operation == MoraAlignmentOperation.Match ||
                    step.Operation == MoraAlignmentOperation.Substitute) &&
                    step.UstxMoraIndex.HasValue)
                {
                    previousMappedUstxIndex = step.UstxMoraIndex;
                }
            }

            return reversed;
        }

        private sealed record BackPointer(
            int PreviousI,
            int PreviousJ,
            double Cost,
            MoraAlignmentOperation Operation);
    }
}
