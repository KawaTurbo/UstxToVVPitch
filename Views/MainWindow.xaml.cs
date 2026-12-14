
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using UstxToVVPitch.Models;
using UstxToVVPitch.Services;

namespace UstxToVVPitch
{
    public partial class MainWindow : Window
    {
        private UstxData? ustxData;
        private string? loadedUstxPath;
        private JsonDocument? vvprojectData;

        private List<NotesExtractor.NoteEvent> notes = new();

        private List<AudioKeyDiagnostic> diagnostics = new();

        private AudioKeyDiagnostic? selectedAudioKeyDiagnostic;

        public MainWindow()
        {
            InitializeComponent();
        }

        /// <summary>
        /// ファイル選択後すぐにUSTXを読み込み、トラック選択を可能にする。
        /// </summary>
        private void BrowseUstxButton_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Filter = "USTX files (*.ustx)|*.ustx|All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                UstxPathTextBox.Text = dialog.FileName;

                try
                {
                    LoadUstxFile(dialog.FileName);
                }
                catch (Exception exception)
                {
                    MessageBox.Show(
                        exception.Message,
                        "USTX読み込みエラー",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        /// <summary>
        /// 手入力されたパスも、入力欄からフォーカスが移った時点で読み込めるようにする。
        /// </summary>
        private void UstxPathTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            string ustxPath = UstxPathTextBox.Text.Trim();

            if (string.IsNullOrWhiteSpace(ustxPath))
            {
                ustxData = null;
                loadedUstxPath = null;
                notes = new List<NotesExtractor.NoteEvent>();
                TrackComboBox.ItemsSource = null;
                TrackComboBox.SelectedIndex = -1;
                TrackComboBox.IsEnabled = false;
                ClearResults();
                return;
            }

            try
            {
                LoadUstxFile(ustxPath);
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    exception.Message,
                    "USTX読み込みエラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// USTXを一度だけ読み込み、解析前にトラックを選択できる状態にする。
        /// </summary>
        private void LoadUstxFile(string ustxPath)
        {
            string fullPath = Path.GetFullPath(ustxPath);

            if (ustxData != null &&
                string.Equals(loadedUstxPath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // 別のファイルを読み込む場合、失敗時も古い選択状態が残らないよう先に破棄する。
            ustxData = null;
            loadedUstxPath = null;
            notes = new List<NotesExtractor.NoteEvent>();
            TrackComboBox.ItemsSource = null;
            TrackComboBox.SelectedIndex = -1;
            TrackComboBox.IsEnabled = false;
            ClearResults();

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("USTXファイルが見つかりません。", fullPath);
            }

            UstxReader ustxReader = new();
            UstxData loadedUstxData = ustxReader.Read(fullPath);

            if (loadedUstxData.Tracks == null || loadedUstxData.Tracks.Count == 0)
            {
                throw new InvalidOperationException("USTXにトラックがありません。");
            }

            List<TrackOption> trackOptions = loadedUstxData.Tracks
                .Select((track, index) => new TrackOption
                {
                    Index = index,
                    Name = $"{index}: {track.TrackName ?? "(名称なし)"}"
                })
                .ToList();

            ustxData = loadedUstxData;
            loadedUstxPath = fullPath;

            TrackComboBox.ItemsSource = trackOptions;
            TrackComboBox.SelectedIndex = 0;
            TrackComboBox.IsEnabled = true;

            ClearResults();
        }

        /// <summary>
        /// ファイル選択を画面上の操作に統一し、入力先の取り違えを防ぐ。
        /// </summary>
        private void BrowseVvprojButton_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new()
            {
                Filter = "VOICEVOX Project files (*.vvproj)|*.vvproj|All files (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                VvprojPathTextBox.Text = dialog.FileName;
            }
        }

        /// <summary>
        /// USTXとVOICEVOX Projectを読み込み、選択トラックの解析結果を画面に表示する。
        /// </summary>
        private void RunTestButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ClearResults();

                string ustxPath = UstxPathTextBox.Text;
                string vvprojPath = VvprojPathTextBox.Text;

                if (!File.Exists(ustxPath))
                {
                    throw new FileNotFoundException("USTXファイルが見つかりません。", ustxPath);
                }

                if (!File.Exists(vvprojPath))
                {
                    throw new FileNotFoundException("VV Projectファイルが見つかりません。", vvprojPath);
                }

                // USTXが未読込、またはパスが変わっている場合だけ読み込む。
                LoadUstxFile(ustxPath);

                // 読み込み済みデータを取得する。
                UstxData loadedUstxData = ustxData
                    ?? throw new InvalidOperationException(
                        "USTXデータが読み込まれていません。");

                if (TrackComboBox.SelectedItem is not TrackOption selectedTrack)
                {
                    throw new InvalidOperationException("トラックを選択してください。");
                }

                // 選択されたトラックからノートを抽出する。
                notes = NotesExtractor.ExtractNotes(
                    loadedUstxData,
                    selectedTrack.Index);

                // VOICEVOX Projectを読み込む
                vvprojectData?.Dispose();
                vvprojectData = VvprojReader.Read(vvprojPath);

                // 今回のテストではaudioKeys[0]を含む不正な構造を許容しない
                JsonElement audioKeys = vvprojectData.RootElement
                    .GetProperty("talk")
                    .GetProperty("audioKeys");

                foreach (JsonElement audioKeyElement in audioKeys.EnumerateArray())
                {
                    string? audioKey = audioKeyElement.GetString();

                    if (string.Equals(audioKey, "audioKeys[0]", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "audioKeys[0] が含まれています。入力したVV Projectを確認してください。");
                    }
                }

                // USTXノートを抽出する
                notes = NotesExtractor.ExtractNotes(loadedUstxData, selectedTrack.Index);

                // VOICEVOXのAudioItemを抽出する
                AudioItemsExtractor audioItemsExtractor = new();
                List<AudioItemText> audioItemTexts =
                    audioItemsExtractor.ExtractAudioItems(vvprojectData);

                MorasExtractor morasExtractor = new();
                List<MorasExtractor.AudioItem> moraAudioItems =
                    morasExtractor.ExtractAudioItems(vvprojectData);

                // AudioKeyとUSTXノート範囲を照合する
                AudioKeyNoteMapper mapper = new();

                List<AudioKeyNoteMatch> noteMatches =
                    mapper.MapAudioKeysToNotes(audioItemTexts, notes);

                // AudioKeyごとのVOICEVOX AudioItemを検索できるようにする
                Dictionary<string, MorasExtractor.AudioItem> moraItemsByKey =
                    moraAudioItems.ToDictionary(
                        item => item.AudioKey,
                        StringComparer.Ordinal);

                MoraAligner moraAligner = new();


                // 直前に確定した候補の終端ノート番号を保持する。
                // 次の候補のStartNoteNumberとの連続性判定に使用する。
                int? previousEndNoteNumber = null;

                // すべての候補についてアラインメントを実行する
                foreach (AudioKeyNoteMatch noteMatch in noteMatches)
                {
                    AudioKeyDiagnostic diagnostic = new()
                    {
                        AudioKey = noteMatch.AudioKey,
                        Text = noteMatch.Text,
                        CandidateCount = noteMatch.Candidates.Count
                    };

                    if (noteMatch.IsNotFound)
                    {
                        diagnostic.Status = "NotFound";
                        diagnostics.Add(diagnostic);

                        // 直前のAudioKeyとの連続性を確認できないため、リセットする。
                        previousEndNoteNumber = null;

                        continue;
                    }

                    if (!moraItemsByKey.TryGetValue(
                        noteMatch.AudioKey,
                        out MorasExtractor.AudioItem? moraAudioItem))
                    {
                        throw new KeyNotFoundException(
                            $"VOICEVOX AudioItemが見つかりません: {noteMatch.AudioKey}");
                    }

                    // 重要：
                    // Ambiguousでも候補ごとのアラインメントを実行する。
                    // 候補情報を捨てずに保持することで、画面下部に詳細を表示できる。
                    List<MoraAlignmentResult> alignmentResults =
                        moraAligner.AlignAudioKey(
                            noteMatch,
                            moraAudioItem,
                            notes);


                    for (int candidateIndex = 0;
                         candidateIndex < noteMatch.Candidates.Count;
                         candidateIndex++)
                    {
                        NoteRangeCandidate candidate =
                            noteMatch.Candidates[candidateIndex];

                        MoraAlignmentResult? alignmentResult =
                            alignmentResults.FirstOrDefault(
                                result => result.CandidateIndex == candidateIndex);

                        int noteCount =
                            candidate.EndNoteIndexExclusive - candidate.StartNoteIndex;

                        string candidateLyrics = string.Concat(
                            notes
                                .Skip(candidate.StartNoteIndex)
                                .Take(noteCount)
                                .Select(note => note.Lyric));

                        CandidateDiagnostic candidateDiagnostic = new()
                        {
                            CandidateIndex = candidateIndex,
                            CandidateNumber = candidateIndex + 1,

                            StartNoteNumber = candidate.StartNoteIndex + 1,
                            EndNoteNumber = candidate.EndNoteIndexExclusive,

                            StartTick = candidate.StartTick,
                            EndTick = candidate.EndTick,

                            NoteCount = noteCount,
                            CandidateLyrics = candidateLyrics,

                            TotalCost = alignmentResult?.TotalCost ?? double.NaN,
                            UstxMoraCount = alignmentResult?.UstxMoraCount ?? 0,
                            VoicevoxMoraCount = alignmentResult?.VoicevoxMoraCount ?? 0,

                            AlignmentSteps = alignmentResult?.Steps
                                .Select(CreateAlignmentStepDiagnostic)
                                .ToList() ?? new List<AlignmentStepDiagnostic>()
                        };

                        diagnostic.Candidates.Add(candidateDiagnostic);
                    }

                    // Statusの判定は従来どおり、候補数とアラインメント結果を基準にする。
                    if (noteMatch.Candidates.Count > 1)
                    {
                        diagnostic.Status = "Ambiguous";
                    }
                    else
                    {
                        CandidateDiagnostic candidate = diagnostic.Candidates[0];

                        diagnostic.Status =
                            candidate.TotalCost == 0.0
                                ? "Aligned"
                                : "MisMatch";
                    }

                    diagnostic.BestCost = diagnostic.Candidates
                        .Select(candidate => candidate.TotalCost)
                        .Where(cost => !double.IsNaN(cost))
                        .DefaultIfEmpty(double.NaN)
                        .Min();

                    // 候補が一つだけなら、その候補を確定する。
                    if (diagnostic.Candidates.Count == 1)
                    {
                        diagnostic.SelectedCandidateIndex = 0;
                    }
                    // 複数候補がある場合は、直前の候補との連続性で判定する。
                    else if (previousEndNoteNumber.HasValue)
                    {
                        List<CandidateDiagnostic> continuousCandidates =
                            diagnostic.Candidates
                                .Where(candidate =>
                                    candidate.StartNoteNumber ==
                                    previousEndNoteNumber.Value + 1)
                                .ToList();

                        // 連続する候補が一つだけの場合に限り、自動選択する。
                        if (continuousCandidates.Count == 1)
                        {
                            diagnostic.SelectedCandidateIndex =
                                continuousCandidates[0].CandidateIndex;
                        }
                    }

                    // 今回の選択結果を次のAudioKeyの判定に引き継ぐ。
                    // 選択できなかった場合は、連続性の根拠がないためリセットする。
                    if (diagnostic.SelectedCandidateIndex.HasValue)
                    {
                        CandidateDiagnostic selectedCandidate =
                            diagnostic.Candidates.Single(
                                candidate =>
                                    candidate.CandidateIndex ==
                                    diagnostic.SelectedCandidateIndex.Value);

                        previousEndNoteNumber = selectedCandidate.EndNoteNumber;
                    }
                    else
                    {
                        previousEndNoteNumber = null;
                    }

                    diagnostics.Add(diagnostic);
                }

                AudioKeyDataGrid.ItemsSource = diagnostics;

                LogTextBox.Text =
                    $"USTX Notes: {notes.Count}\n" +
                    $"AudioItems: {audioItemTexts.Count}\n" +
                    $"VOICEVOX AudioItems: {moraAudioItems.Count}\n" +
                    $"Aligned: {diagnostics.Count(item => item.Status == "Aligned")}\n" +
                    $"MisMatch: {diagnostics.Count(item => item.Status == "MisMatch")}\n" +
                    $"Ambiguous: {diagnostics.Count(item => item.Status == "Ambiguous")}\n" +
                    $"NotFound: {diagnostics.Count(item => item.Status == "NotFound")}\n";

                LogTextBox.AppendText("\n解析が完了しました。");
            }
            catch (Exception exception)
            {
                MessageBox.Show(
                    exception.Message,
                    "解析エラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                LogTextBox.AppendText(
                    $"\nERROR: {exception.Message}");
            }
        }

        /// <summary>
        /// AudioKeyごとに候補選択を保持し、誤った候補の自動採用を防ぐ。
        /// </summary>
        private void AudioKeyDataGrid_SelectionChanged(
            object sender,
            System.Windows.Controls.SelectionChangedEventArgs e)
        {
            selectedAudioKeyDiagnostic =
                AudioKeyDataGrid.SelectedItem as AudioKeyDiagnostic;

            CandidateDataGrid.ItemsSource = null;
            AlignmentDataGrid.ItemsSource = null;

            if (selectedAudioKeyDiagnostic == null)
            {
                return;
            }

            CandidateDataGrid.ItemsSource =
                selectedAudioKeyDiagnostic.Candidates;

            if (selectedAudioKeyDiagnostic.SelectedCandidateIndex.HasValue)
            {
                CandidateDataGrid.SelectedIndex =
                    selectedAudioKeyDiagnostic.SelectedCandidateIndex.Value;
            }
            else
            {
                CandidateDataGrid.SelectedIndex = -1;
            }
        }

        /// <summary>
        /// 画面で選択した候補を保存処理でも使用できるように保持する。
        /// </summary>
        private void CandidateDataGrid_SelectionChanged(
            object sender,
            System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (CandidateDataGrid.SelectedItem is not CandidateDiagnostic candidate)
            {
                AlignmentDataGrid.ItemsSource = null;
                return;
            }

            if (selectedAudioKeyDiagnostic != null)
            {
                selectedAudioKeyDiagnostic.SelectedCandidateIndex =
                    candidate.CandidateIndex;
            }

            AlignmentDataGrid.ItemsSource = candidate.AlignmentSteps;
        }

        /// <summary>
        /// 画面で選択した候補を使用してピッチを適用し、別ファイルに保存する。
        /// </summary>
        private void SaveVvprojButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ustxData == null || vvprojectData == null)
                {
                    throw new InvalidOperationException(
                        "先に解析を実行してください。");
                }

                if (TrackComboBox.SelectedItem is not TrackOption selectedTrack)
                {
                    throw new InvalidOperationException(
                        "USTXのトラックを選択してください。");
                }

                string sourceVvprojPath = VvprojPathTextBox.Text;

                if (!File.Exists(sourceVvprojPath))
                {
                    throw new FileNotFoundException(
                        "元のVOICEVOX Projectファイルが見つかりません。",
                        sourceVvprojPath);
                }

                // Ambiguousの項目について、候補選択が完了しているか確認する。
                List<AudioKeyDiagnostic> unselectedDiagnostics = diagnostics
                    .Where(item =>
                        item.CandidateCount > 1 &&
                        !item.SelectedCandidateIndex.HasValue)
                    .ToList();

                if (unselectedDiagnostics.Count > 0)
                {
                    string unselectedKeys = string.Join(
                        Environment.NewLine,
                        unselectedDiagnostics.Select(item => item.AudioKey));

                    throw new InvalidOperationException(
                        "候補が選択されていないAmbiguous項目があります。"
                        + Environment.NewLine
                        + unselectedKeys
                        + Environment.NewLine
                        + "各項目の候補を選択してから保存してください。");
                }

                // AudioKeyごとに画面で選択した候補番号を渡す。
                Dictionary<string, int> selectedCandidateIndices = diagnostics
                    .Where(item => item.SelectedCandidateIndex.HasValue)
                    .ToDictionary(
                        item => item.AudioKey,
                        item => item.SelectedCandidateIndex!.Value,
                        StringComparer.Ordinal);

                SaveFileDialog dialog = new()
                {
                    Title = "ピッチ適用済みVOICEVOX Projectの保存",
                    Filter = "VOICEVOX Project files (*.vvproj)|*.vvproj|All files (*.*)|*.*",
                    DefaultExt = ".vvproj",
                    AddExtension = true,
                    OverwritePrompt = true,
                    FileName =
                        $"{Path.GetFileNameWithoutExtension(sourceVvprojPath)}_pitch.vvproj"
                };

                if (dialog.ShowDialog() != true)
                {
                    return;
                }

                CoreLogic coreLogic = new();


                MoraMismatchDecision HandleMismatch(
                    string audioKey,
                    MoraAlignmentStep step,
                    MorasExtractor.Mora? targetMora)
                {
                    MoraMismatchDecision decision = ShowMismatchConfirmation(
                        audioKey,
                        step,
                        targetMora);

                    if (decision.Correction != null)
                    {
                        MoraCorrection correction = decision.Correction;

                        string logEntry =
                            $"[Mora Corrected] AudioKey: {audioKey}, " +
                            $"VOICEVOX: {step.VoicevoxMoraText ?? "-"} -> {correction.Text}, " +
                            $"Vowel: {correction.Vowel}, " +
                            $"Consonant: {correction.Consonant ?? "(なし)"}";

                        LogTextBox.AppendText(Environment.NewLine + logEntry);
                    }
                    else if (decision.Continue)
                    {
                        string logEntry =
                            $"[Ignored Mismatch] AudioKey: {audioKey}, " +
                            $"Operation: {step.Operation}, " +
                            $"USTX: {step.UstxMoraText ?? "-"}, " +
                            $"VOICEVOX: {step.VoicevoxMoraText ?? "-"}, " +
                            $"USTX Note Index: {step.UstxNoteIndex?.ToString() ?? "-"}";

                        LogTextBox.AppendText(Environment.NewLine + logEntry);
                    }

                    return decision;
                }

                coreLogic.Execute(
                    ustxData,
                    selectedTrack.Index,
                    vvprojectData,
                    sourceVvprojPath,
                    dialog.FileName,
                    selectedCandidateIndices,
                    HandleMismatch);


                LogTextBox.AppendText(
                    $"\nピッチ適用済みファイルを保存しました。\n{dialog.FileName}");

                MessageBox.Show(
                    $"ピッチ適用済みVOICEVOX Projectを保存しました。\n\n{dialog.FileName}",
                    "保存完了",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (OperationCanceledException exception)
            {
                LogTextBox.AppendText(
                    $"\n保存をキャンセルしました: {exception.Message}");

                MessageBox.Show(
                    "保存処理をキャンセルしました。\n出力ファイルは作成されていません。",
                    "保存キャンセル",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception exception)
            {
                LogTextBox.AppendText(
                    $"\n保存エラー: {exception.Message}");

                MessageBox.Show(
                    exception.Message,
                    "保存エラー",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }


        /// <summary>
        /// 不一致箇所の読みを編集するか、無視するか、処理を中止するか選択させる。
        /// </summary>
        private MoraMismatchDecision ShowMismatchConfirmation(
            string audioKey,
            MoraAlignmentStep step,
            MorasExtractor.Mora? targetMora)
        {
            MoraMismatchDecision result = new()
            {
                Continue = false
            };

            Window dialog = new()
            {
                Title = "モーラ不一致の修正",
                Owner = this,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize
            };

            StackPanel root = new()
            {
                Margin = new Thickness(16)
            };

            TextBlock message = new()
            {
                Text =
                    "モーラ不一致が見つかりました。\n" +
                    "VOICEVOX側の読みを修正するか、無視して続行できます。",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            };

            TextBlock details = new()
            {
                Text =
                    $"AudioKey: {audioKey}{Environment.NewLine}" +
                    $"Operation: {step.Operation}{Environment.NewLine}" +
                    $"USTX Mora: {step.UstxMoraText ?? "-"}{Environment.NewLine}" +
                    $"VOICEVOX Mora: {step.VoicevoxMoraText ?? "-"}{Environment.NewLine}" +
                    $"USTX Note Index: {step.UstxNoteIndex?.ToString() ?? "-"}",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            };

            TextBox textBox = new()
            {
                Text = targetMora?.Text ?? "",
                Margin = new Thickness(0, 4, 0, 10),
                IsEnabled = targetMora != null
            };

            TextBox vowelBox = new()
            {
                Text = targetMora?.Vowel ?? "",
                Margin = new Thickness(0, 4, 0, 10),
                IsEnabled = targetMora != null
            };

            TextBox consonantBox = new()
            {
                Text = targetMora?.Consonant ?? "",
                Margin = new Thickness(0, 4, 0, 16),
                IsEnabled = targetMora != null
            };

            root.Children.Add(message);
            root.Children.Add(details);

            root.Children.Add(new TextBlock
            {
                Text = "text（読み）"
            });
            root.Children.Add(textBox);

            root.Children.Add(new TextBlock
            {
                Text = "vowel（母音）"
            });
            root.Children.Add(vowelBox);

            root.Children.Add(new TextBlock
            {
                Text = "consonant（子音。不要なら空欄）"
            });
            root.Children.Add(consonantBox);

            StackPanel buttons = new()
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            Button correctButton = new()
            {
                Content = "修正して再照合",
                Width = 130,
                Margin = new Thickness(0, 0, 8, 0),
                IsDefault = true,
                IsEnabled = targetMora != null
            };

            Button ignoreButton = new()
            {
                Content = "不一致を無視",
                Width = 110,
                Margin = new Thickness(0, 0, 8, 0)
            };

            Button cancelButton = new()
            {
                Content = "キャンセル",
                Width = 100,
                IsCancel = true
            };

            correctButton.Click += (_, _) =>
            {
                string text = textBox.Text.Trim();
                string vowel = vowelBox.Text.Trim();
                string consonant = consonantBox.Text.Trim();

                if (string.IsNullOrWhiteSpace(text))
                {
                    MessageBox.Show(
                        "textを入力してください。",
                        "入力エラー",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (string.IsNullOrWhiteSpace(vowel))
                {
                    MessageBox.Show(
                        "vowelを入力してください。",
                        "入力エラー",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                result = new MoraMismatchDecision
                {
                    Continue = true,
                    Correction = new MoraCorrection
                    {
                        AudioKey = audioKey,
                        AccentPhraseIndex =
                            step.VoicevoxAccentPhraseIndex!.Value,
                        MoraIndex =
                            step.VoicevoxMoraIndexInAccentPhrase!.Value,
                        Text = text,
                        Vowel = vowel,
                        Consonant = string.IsNullOrEmpty(consonant)
                            ? null
                            : consonant
                    }
                };

                dialog.DialogResult = true;
            };

            ignoreButton.Click += (_, _) =>
            {
                result = new MoraMismatchDecision
                {
                    Continue = true,
                    Correction = null
                };

                dialog.DialogResult = true;
            };

            cancelButton.Click += (_, _) =>
            {
                result = new MoraMismatchDecision
                {
                    Continue = false,
                    Correction = null
                };

                dialog.DialogResult = false;
            };

            buttons.Children.Add(correctButton);
            buttons.Children.Add(ignoreButton);
            buttons.Children.Add(cancelButton);

            root.Children.Add(buttons);

            dialog.Content = root;
            dialog.ShowDialog();

            return result;
        }


        /// <summary>
        /// アラインメント結果を画面表示用の行データへ変換する。
        /// </summary>
        private static AlignmentStepDiagnostic CreateAlignmentStepDiagnostic(
            MoraAlignmentStep step)
        {
            return new AlignmentStepDiagnostic
            {
                Operation = step.Operation.ToString(),

                UstxNoteNumber = step.UstxNoteIndex.HasValue
                    ? (step.UstxNoteIndex.Value + 1).ToString()
                    : "-",

                UstxMoraText = step.UstxMoraText ?? "-",

                VoicevoxAccentPhraseNumber =
                    step.VoicevoxAccentPhraseIndex.HasValue
                        ? (step.VoicevoxAccentPhraseIndex.Value + 1).ToString()
                        : "-",

                VoicevoxMoraText = step.VoicevoxMoraText ?? "-",

                VoicevoxMoraNumber =
                    step.VoicevoxMoraIndexInAccentPhrase.HasValue
                        ? (step.VoicevoxMoraIndexInAccentPhrase.Value + 1).ToString()
                        : "-",

                Cost = step.Cost,
                CumulativeCost = step.CumulativeCost
            };
        }

        /// <summary>
        /// 前回の解析結果が次回の解析に混入しないよう、表示状態を初期化する。
        /// </summary>
        private void ClearResults()
        {
            diagnostics.Clear();

            AudioKeyDataGrid.ItemsSource = null;
            CandidateDataGrid.ItemsSource = null;
            AlignmentDataGrid.ItemsSource = null;

            LogTextBox.Clear();
        }

        /// <summary>
        /// トラック選択用の表示情報を保持する。
        /// </summary>
        private sealed class TrackOption
        {
            public int Index { get; init; }
            public string Name { get; init; } = "";
        }

        private sealed class AudioKeyDiagnostic
        {
            public string AudioKey { get; init; } = "";
            public string Text { get; init; } = "";
            public string Status { get; set; } = "";

            public int CandidateCount { get; init; }
            public double BestCost { get; set; }

            public int? SelectedCandidateIndex { get; set; }

            public List<CandidateDiagnostic> Candidates { get; } = new();
        }

        /// <summary>
        /// 候補ごとのノート範囲とアラインメント結果を保持する。
        /// </summary>
        private sealed class CandidateDiagnostic
        {
            public int CandidateIndex { get; init; }
            public int CandidateNumber { get; init; }

            public int StartNoteNumber { get; init; }
            public int EndNoteNumber { get; init; }

            public int StartTick { get; init; }
            public int EndTick { get; init; }

            public int NoteCount { get; init; }
            public string CandidateLyrics { get; init; } = "";

            public double TotalCost { get; init; }

            public int UstxMoraCount { get; init; }
            public int VoicevoxMoraCount { get; init; }

            public List<AlignmentStepDiagnostic> AlignmentSteps { get; init; } = new();
        }

        /// <summary>
        /// アラインメントの各操作を画面表示用に保持する。
        /// </summary>
        private sealed class AlignmentStepDiagnostic
        {
            public string Operation { get; init; } = "";

            public string UstxNoteNumber { get; init; } = "";
            public string UstxMoraText { get; init; } = "";

            public string VoicevoxAccentPhraseNumber { get; init; } = "";
            public string VoicevoxMoraText { get; init; } = "";
            public string VoicevoxMoraNumber { get; init; } = "";

            public double Cost { get; init; }
            public double CumulativeCost { get; init; }
        }
    }
}
