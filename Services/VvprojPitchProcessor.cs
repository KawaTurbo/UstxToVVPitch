using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using UstxToVVPitch.Models;

namespace UstxToVVPitch.Services
{
    /// <summary>
    /// VV Projectの各モーラに設定するピッチと位置を保持する。
    /// </summary>
    internal sealed class MoraPitchAssignment
    {
        public string AudioKey { get; init; } = "";
        public int AccentPhraseIndex { get; init; }
        public int MoraIndex { get; init; }
        public int NoteIndex { get; init; }
        public float Pitch { get; init; }
    }

    /// <summary>
    /// VOICEVOX側のモーラ読みの修正内容と対象位置を保持する。
    /// </summary>
    internal sealed class MoraCorrection
    {
        public string AudioKey { get; init; } = "";
        public int AccentPhraseIndex { get; init; }
        public int MoraIndex { get; init; }
        public string Text { get; init; } = "";
        public string Vowel { get; init; } = "";
        public string? Consonant { get; init; }
    }

    /// <summary>
    /// 不一致確認ダイアログで選択された処理を保持する。
    /// </summary>
    internal sealed class MoraMismatchDecision
    {
        public bool Continue { get; init; }
        public MoraCorrection? Correction { get; init; }
    }

    internal sealed class VvprojPitchProcessor
    {
        private readonly AudioItemsExtractor audioItemsExtractor = new();
        private readonly MorasExtractor morasExtractor = new();
        private readonly AudioKeyNoteMapper audioKeyNoteMapper = new();
        private readonly MoraAligner moraAligner = new();
        private readonly VvprojPitchWriter vvprojPitchWriter = new();

        /// <summary>
        /// 誤った対応付けによるピッチ変更を避けるため、全対応関係を検証してから保存する。
        /// </summary>
        public void Process(
            UstxData ustxData,
            int trackIndex,
            JsonDocument vvprojectData,
            string sourceVvprojPath,
            string outputVvprojPath,
            IReadOnlyDictionary<string, int> selectedCandidateIndices,
            Func<
                string,
                MoraAlignmentStep,
                MorasExtractor.Mora?,
                MoraMismatchDecision> handleMismatch)
        {
            ArgumentNullException.ThrowIfNull(ustxData);
            ArgumentNullException.ThrowIfNull(vvprojectData);
            ArgumentNullException.ThrowIfNull(selectedCandidateIndices);
            ArgumentNullException.ThrowIfNull(handleMismatch);

            if (!vvprojectData.RootElement.TryGetProperty(
                "talk",
                out JsonElement talkElement) ||
                !talkElement.TryGetProperty(
                    "audioKeys",
                    out JsonElement audioKeysElement) ||
                audioKeysElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidOperationException(
                    "VOICEVOX Projectのtalk.audioKeysを読み取れません。");
            }

            foreach (JsonElement audioKeyElement in audioKeysElement.EnumerateArray())
            {
                string? audioKey = audioKeyElement.GetString();

                if (string.Equals(
                    audioKey,
                    "audioKeys[0]",
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "audioKeys[0] が含まれています。"
                        + "入力したVOICEVOX Projectを確認してください。");
                }
            }

            List<NotesExtractor.NoteEvent> notes =
                NotesExtractor.ExtractNotes(ustxData, trackIndex);

            if (notes.Count == 0)
            {
                throw new InvalidOperationException(
                    "対象トラックにUSTXノートがありません。");
            }

            List<AudioItemText> audioItemTexts =
                audioItemsExtractor.ExtractAudioItems(vvprojectData);

            List<MorasExtractor.AudioItem> moraAudioItems =
                morasExtractor.ExtractAudioItems(vvprojectData);

            List<AudioKeyNoteMatch> noteMatches =
                audioKeyNoteMapper.MapAudioKeysToNotes(
                    audioItemTexts,
                    notes);

            Dictionary<string, MorasExtractor.AudioItem> moraAudioItemsByKey =
                moraAudioItems.ToDictionary(
                    item => item.AudioKey,
                    StringComparer.Ordinal);

            var assignments = new List<MoraPitchAssignment>();
            var assignedMoraKeys = new HashSet<string>();
            var assignedNoteIndices = new HashSet<int>();

            // 全AudioKeyの修正内容を保持し、最後に出力JSONへ反映する。
            var corrections = new List<MoraCorrection>();

            // ユーザーが不一致を許容したUSTXノートを記録する。
            // 最終的な未割り当てノート検証から除外するために使用する。
            var ignoredNoteIndices = new HashSet<int>();

            foreach (AudioKeyNoteMatch noteMatch in noteMatches)
            {
                if (noteMatch.Candidates.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"AudioKey '{noteMatch.AudioKey}' に対応するノート範囲がありません。");
                }

                int selectedCandidateIndex = 0;

                if (noteMatch.Candidates.Count > 1)
                {
                    if (!selectedCandidateIndices.TryGetValue(
                        noteMatch.AudioKey,
                        out selectedCandidateIndex))
                    {
                        throw new InvalidOperationException(
                            $"AudioKey '{noteMatch.AudioKey}' の候補が選択されていません。");
                    }

                    if (selectedCandidateIndex < 0 ||
                        selectedCandidateIndex >= noteMatch.Candidates.Count)
                    {
                        throw new InvalidOperationException(
                            $"AudioKey '{noteMatch.AudioKey}' の候補選択番号が不正です。");
                    }
                }

                if (!moraAudioItemsByKey.TryGetValue(
                    noteMatch.AudioKey,
                    out MorasExtractor.AudioItem? moraAudioItem))
                {
                    throw new InvalidOperationException(
                        $"AudioKey '{noteMatch.AudioKey}' のモーラ情報がありません。");
                }


                // ユーザーが無視した不一致を再表示しないために記録する。
                var ignoredMismatchKeys = new HashSet<string>();

                // 修正後のモーラ情報を使って、アラインメントを繰り返し実行する。
                MoraAlignmentResult? alignment = null;

                while (true)
                {
                    List<MoraAlignmentResult> alignmentResults =
                        moraAligner.AlignAudioKey(
                            noteMatch,
                            moraAudioItem,
                            notes);

                    alignment = alignmentResults.SingleOrDefault(
                        result => result.CandidateIndex == selectedCandidateIndex);

                    if (alignment == null)
                    {
                        throw new InvalidOperationException(
                            $"AudioKey '{noteMatch.AudioKey}' の選択候補に対応するアラインメント結果がありません。");
                    }

                    MoraAlignmentStep? mismatchStep = alignment.Steps.FirstOrDefault(step =>
                    {
                        bool isIgnorableSmallTsuMismatch =
                            step.Operation == MoraAlignmentOperation.Substitute &&
                            string.Equals(
                                step.UstxMoraText,
                                "っ",
                                StringComparison.Ordinal);

                        bool isIgnorableExtraVoicevoxSmallTsu =
                            step.Operation == MoraAlignmentOperation.ExtraVoicevoxMora &&
                            string.Equals(
                                step.VoicevoxMoraText,
                                "っ",
                                StringComparison.Ordinal);

                        bool isMismatch =
                            step.Operation != MoraAlignmentOperation.Match &&
                            step.Operation != MoraAlignmentOperation.LongVowelExtension &&
                            !isIgnorableSmallTsuMismatch &&
                            !isIgnorableExtraVoicevoxSmallTsu;

                        string mismatchKey = CreateMismatchKey(step);

                        return isMismatch &&
                            !ignoredMismatchKeys.Contains(mismatchKey);
                    });

                    // 未処理の不一致がなければ、照合を終了する。
                    if (mismatchStep == null)
                    {
                        break;
                    }

                    MorasExtractor.Mora? targetMora = null;

                    // VOICEVOX側に対応するモーラがある場合だけ編集可能にする。
                    if (mismatchStep.VoicevoxAccentPhraseIndex.HasValue &&
                        mismatchStep.VoicevoxMoraIndexInAccentPhrase.HasValue)
                    {
                        int phraseIndex =
                            mismatchStep.VoicevoxAccentPhraseIndex.Value;

                        int moraIndex =
                            mismatchStep.VoicevoxMoraIndexInAccentPhrase.Value;

                        if (phraseIndex >= 0 &&
                            phraseIndex < moraAudioItem.AccentPhrases.Count)
                        {
                            List<MorasExtractor.Mora> moras =
                                moraAudioItem.AccentPhrases[phraseIndex].Moras;

                            if (moraIndex >= 0 && moraIndex < moras.Count)
                            {
                                targetMora = moras[moraIndex];
                            }
                        }
                    }

                    MoraMismatchDecision decision = handleMismatch(
                        noteMatch.AudioKey,
                        mismatchStep,
                        targetMora);

                    if (!decision.Continue)
                    {
                        throw new OperationCanceledException(
                            "モーラ不一致が確認されたため、保存処理をキャンセルしました。");
                    }

                    if (decision.Correction != null)
                    {
                        if (targetMora == null)
                        {
                            throw new InvalidOperationException(
                                "修正対象のVOICEVOXモーラを取得できません。");
                        }

                        MoraCorrection correction = decision.Correction;

                        // 変更がない場合は、再照合が無限に繰り返されるため拒否する。
                        if (string.Equals(targetMora.Text, correction.Text, StringComparison.Ordinal) &&
                            string.Equals(targetMora.Vowel, correction.Vowel, StringComparison.Ordinal) &&
                            string.Equals(targetMora.Consonant, correction.Consonant, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException(
                                "読みが変更されていません。少なくとも1項目を変更してください。");
                        }

                        targetMora.Text = correction.Text;
                        targetMora.Vowel = correction.Vowel;
                        targetMora.Consonant = correction.Consonant;

                        corrections.Add(new MoraCorrection
                        {
                            AudioKey = noteMatch.AudioKey,
                            AccentPhraseIndex = mismatchStep.VoicevoxAccentPhraseIndex!.Value,
                            MoraIndex = mismatchStep.VoicevoxMoraIndexInAccentPhrase!.Value,
                            Text = correction.Text,
                            Vowel = correction.Vowel,
                            Consonant = correction.Consonant
                        });

                        // モーラ情報を修正したので、先頭から再照合する。
                        continue;
                    }

                    // 修正せず無視する場合は、同じ不一致を再表示しない。
                    ignoredMismatchKeys.Add(CreateMismatchKey(mismatchStep));

                    if (mismatchStep.UstxNoteIndex.HasValue)
                    {
                        ignoredNoteIndices.Add(mismatchStep.UstxNoteIndex.Value);
                    }
                }

                // ここから先は、確定したアラインメント結果を使ってピッチを割り当てる。
                foreach (MoraAlignmentStep step in alignment!.Steps)
                {
                    bool isIgnorableExtraVoicevoxSmallTsu =
                        step.Operation == MoraAlignmentOperation.ExtraVoicevoxMora &&
                        string.Equals(
                            step.VoicevoxMoraText,
                            "っ",
                            StringComparison.Ordinal);

                    if (isIgnorableExtraVoicevoxSmallTsu)
                    {
                        continue;
                    }

                    if (step.Operation != MoraAlignmentOperation.Match &&
                        step.Operation != MoraAlignmentOperation.LongVowelExtension)
                    {
                        if (ignoredMismatchKeys.Contains(CreateMismatchKey(step)))
                        {
                            continue;
                        }

                        bool isIgnorableSmallTsuMismatch =
                            step.Operation == MoraAlignmentOperation.Substitute &&
                            string.Equals(
                                step.UstxMoraText,
                                "っ",
                                StringComparison.Ordinal);

                        if (!isIgnorableSmallTsuMismatch)
                        {
                            throw new InvalidOperationException(
                                "未処理のモーラ不一致が残っています。");
                        }
                    }

                    if (!step.UstxNoteIndex.HasValue ||
                        !step.VoicevoxAccentPhraseIndex.HasValue ||
                        !step.VoicevoxMoraIndexInAccentPhrase.HasValue)
                    {
                        throw new InvalidOperationException(
                            $"AudioKey '{noteMatch.AudioKey}' の対応情報が不完全です。");
                    }

                    int noteIndex = step.UstxNoteIndex.Value;
                    int accentPhraseIndex =
                        step.VoicevoxAccentPhraseIndex.Value;
                    int moraIndex =
                        step.VoicevoxMoraIndexInAccentPhrase.Value;

                    if (noteIndex < 0 || noteIndex >= notes.Count)
                    {
                        throw new InvalidOperationException(
                            $"不正なUSTXノートインデックスです: {noteIndex}");
                    }

                    string moraKey =
                        $"{noteMatch.AudioKey}:{accentPhraseIndex}:{moraIndex}";

                    if (!assignedMoraKeys.Add(moraKey))
                    {
                        throw new InvalidOperationException(
                            $"同じVOICEVOXモーラに複数の割り当てがあります: {moraKey}");
                    }

                    assignedNoteIndices.Add(noteIndex);

                    float pitch =
                        TempoConverter.ToneToPitch(notes[noteIndex].Tone);

                    assignments.Add(new MoraPitchAssignment
                    {
                        AudioKey = noteMatch.AudioKey,
                        AccentPhraseIndex = accentPhraseIndex,
                        MoraIndex = moraIndex,
                        NoteIndex = noteIndex,
                        Pitch = pitch
                    });
                }
            }

            List<int> unassignedNoteIndices = Enumerable
                .Range(0, notes.Count)
                .Where(index =>
                    !assignedNoteIndices.Contains(index) &&
                    !ignoredNoteIndices.Contains(index))
                .ToList();

            if (unassignedNoteIndices.Count > 0)
            {
                throw new InvalidOperationException(
                    "VOICEVOXモーラに対応しないUSTXノートがあります: "
                    + string.Join(", ", unassignedNoteIndices));
            }

            // すべての検証が成功した後に限り、出力ファイルを作成する。
            vvprojPitchWriter.Write(
                vvprojectData,
                assignments,
                corrections,
                sourceVvprojPath,
                outputVvprojPath);
        }

        /// <summary>
        /// 同じ不一致を再表示しないよう、照合操作と対象位置から識別キーを作る。
        /// </summary>
        private static string CreateMismatchKey(MoraAlignmentStep step)
        {
            return string.Join(
                ":",
                step.Operation,
                step.UstxNoteIndex?.ToString() ?? "-",
                step.VoicevoxAccentPhraseIndex?.ToString() ?? "-",
                step.VoicevoxMoraIndexInAccentPhrase?.ToString() ?? "-");
        }
    }
}