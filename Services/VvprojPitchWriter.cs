using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace UstxToVVPitch.Services
{
    internal sealed class VvprojPitchWriter
    {
        /// <summary>
        /// 元のVOICEVOXプロジェクトを直接破壊しないよう、別のJSONツリーを編集して保存する。
        /// </summary>
        public void Write(
            JsonDocument sourceData,
            IReadOnlyList<MoraPitchAssignment> assignments,
            IReadOnlyList<MoraCorrection> corrections,
            string sourceFilePath,
            string outputFilePath)
        {
            ArgumentNullException.ThrowIfNull(sourceData);
            ArgumentNullException.ThrowIfNull(assignments);
            ArgumentNullException.ThrowIfNull(corrections);

            if (string.IsNullOrWhiteSpace(outputFilePath))
            {
                throw new ArgumentException(
                    "出力ファイルパスが指定されていません。",
                    nameof(outputFilePath));
            }

            string fullOutputPath = Path.GetFullPath(outputFilePath);

            if (!string.IsNullOrWhiteSpace(sourceFilePath))
            {
                string fullSourcePath = Path.GetFullPath(sourceFilePath);

                if (string.Equals(
                    fullSourcePath,
                    fullOutputPath,
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "元のVV Projectと同じパスには保存できません。");
                }
            }

            JsonNode rootNode =
                JsonNode.Parse(sourceData.RootElement.GetRawText())
                ?? throw new JsonException("VV ProjectのJSONを読み込めません。");

            JsonObject rootObject = rootNode.AsObject();
            JsonObject talkObject =
                rootObject["talk"]?.AsObject()
                ?? throw new JsonException("talkが見つかりません。");

            JsonObject audioItemsObject =
                talkObject["audioItems"]?.AsObject()
                ?? throw new JsonException("audioItemsが見つかりません。");

            // ピッチを書き込む前に、ユーザーが修正した読みを出力JSONへ反映する。
            foreach (MoraCorrection correction in corrections)
            {
                JsonObject mora = GetMora(
                    audioItemsObject,
                    correction.AudioKey,
                    correction.AccentPhraseIndex,
                    correction.MoraIndex);

                mora["text"] = JsonValue.Create(correction.Text);
                mora["vowel"] = JsonValue.Create(correction.Vowel);

                if (correction.Consonant == null)
                {
                    mora.Remove("consonant");
                }
                else
                {
                    mora["consonant"] = JsonValue.Create(correction.Consonant);
                }
            }

            foreach (MoraPitchAssignment assignment in assignments)
            {
                if (!float.IsFinite(assignment.Pitch))
                {
                    throw new InvalidOperationException(
                        $"不正なピッチ値です: {assignment.Pitch}");
                }

                JsonObject audioItem =
                    audioItemsObject[assignment.AudioKey]?.AsObject()
                    ?? throw new JsonException(
                        $"AudioKey '{assignment.AudioKey}' が見つかりません。");

                JsonArray accentPhrases =
                    audioItem["query"]?["accentPhrases"]?.AsArray()
                    ?? throw new JsonException(
                        $"AudioKey '{assignment.AudioKey}' のaccentPhrasesが見つかりません。");

                if (assignment.AccentPhraseIndex < 0 ||
                    assignment.AccentPhraseIndex >= accentPhrases.Count)
                {
                    throw new IndexOutOfRangeException(
                        $"アクセント句のインデックスが範囲外です: "
                        + assignment.AccentPhraseIndex);
                }

                JsonObject accentPhrase =
                    accentPhrases[assignment.AccentPhraseIndex]?.AsObject()
                    ?? throw new JsonException("アクセント句が不正です。");

                JsonArray moras =
                    accentPhrase["moras"]?.AsArray()
                    ?? throw new JsonException("morasが見つかりません。");

                if (assignment.MoraIndex < 0 ||
                    assignment.MoraIndex >= moras.Count)
                {
                    throw new IndexOutOfRangeException(
                        $"モーラのインデックスが範囲外です: "
                        + assignment.MoraIndex);
                }

                JsonObject mora =
                    moras[assignment.MoraIndex]?.AsObject()
                    ?? throw new JsonException("モーラが不正です。");

                mora["pitch"] = JsonValue.Create(assignment.Pitch);
            }

            string outputDirectory =
                Path.GetDirectoryName(fullOutputPath)
                ?? throw new InvalidOperationException(
                    "出力先ディレクトリを取得できません。");

            Directory.CreateDirectory(outputDirectory);

            string outputJson = rootNode.ToJsonString(
                new JsonSerializerOptions
                {
                    WriteIndented = true
                });

            File.WriteAllText(fullOutputPath, outputJson);
        }

        /// <summary>
        /// 修正対象のモーラをJSONツリーから取得し、誤った位置への書き込みを防ぐ。
        /// </summary>
        private static JsonObject GetMora(
            JsonObject audioItemsObject,
            string audioKey,
            int accentPhraseIndex,
            int moraIndex)
        {
            JsonObject audioItem =
                audioItemsObject[audioKey]?.AsObject()
                ?? throw new JsonException(
                    $"AudioKey '{audioKey}' が見つかりません。");

            JsonArray accentPhrases =
                audioItem["query"]?["accentPhrases"]?.AsArray()
                ?? throw new JsonException(
                    $"AudioKey '{audioKey}' のaccentPhrasesが見つかりません。");

            if (accentPhraseIndex < 0 ||
                accentPhraseIndex >= accentPhrases.Count)
            {
                throw new IndexOutOfRangeException(
                    $"アクセント句のインデックスが範囲外です: {accentPhraseIndex}");
            }

            JsonObject accentPhrase =
                accentPhrases[accentPhraseIndex]?.AsObject()
                ?? throw new JsonException("アクセント句が不正です。");

            JsonArray moras =
                accentPhrase["moras"]?.AsArray()
                ?? throw new JsonException("morasが見つかりません。");

            if (moraIndex < 0 || moraIndex >= moras.Count)
            {
                throw new IndexOutOfRangeException(
                    $"モーラのインデックスが範囲外です: {moraIndex}");
            }

            return moras[moraIndex]?.AsObject()
                ?? throw new JsonException("モーラが不正です。");
        }
    }
}