using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace UstxToVVPitch.Services
{
    internal class MorasExtractor
    {
        public class AudioItem
        {
            public string AudioKey { get; set; } = string.Empty;

            public string Text { get; set; } = string.Empty;

            public List<AccentPhrase> AccentPhrases { get; set; } = new();
        }

        public class AccentPhrase
        {
            public List<Mora> Moras { get; set; } = new();
            public PauseMora? PauseMora { get; set; }
        }

        public class Mora(string text, string vowel, float vowelLength, float pitch, string? consonant, float? consonantLength)
        {
            public string Text { get; set; } = text;
            public string Vowel { get; set; } = vowel;
            public float VowelLength { get; set; } = vowelLength;
            public float Pitch { get; set; } = pitch;
            public string? Consonant { get; set; } = consonant;
            public float? ConsonantLength { get; set; } = consonantLength;
        }

        public class PauseMora
        {
            public string Text { get; set; } = "、";
            public string Vowel { get; set; } = "pau";
            public float VowelLength { get; set; }
            public float Pitch { get; set; } = 0.0f;
        }


        public List<AudioItem> ExtractAudioItems(JsonDocument vvprojectData)
        {
            var audioItems = new List<AudioItem>();

            JsonElement root = vvprojectData.RootElement;

            JsonElement talk = root.GetProperty("talk");

            JsonElement audioKeys = talk.GetProperty("audioKeys");
            JsonElement audioItemsElement = talk.GetProperty("audioItems");

            foreach (JsonElement audioKeyElement in audioKeys.EnumerateArray())
            {
                string audioKey = audioKeyElement.GetString() 
                    ?? throw new JsonException("Audio key is null");

                JsonElement audioItemElement = audioItemsElement
                    .GetProperty(audioKey);

                JsonElement text = audioItemElement.GetProperty("text");

                JsonElement accentPhrasesElement = audioItemElement
                    .GetProperty("query")
                    .GetProperty("accentPhrases");

                AudioItem item = new()
                {
                    AudioKey = audioKey,
                    Text = text.GetString() ?? string.Empty,
                    AccentPhrases = new List<AccentPhrase>()
                };


                foreach (JsonElement accentPhraseElement in accentPhrasesElement.EnumerateArray())
                {

                    AccentPhrase accentPhrase = new()
                    {
                        Moras = new List<Mora>()
                    };


                    if (accentPhraseElement.TryGetProperty("pauseMora", out JsonElement pauseMoraElement)
                        && pauseMoraElement.ValueKind != JsonValueKind.Null)
                    {
                        PauseMora pauseMora = new()
                        {
                            Text = pauseMoraElement.GetProperty("text").GetString() ?? "、",
                            Vowel = pauseMoraElement.GetProperty("vowel").GetString() ?? "pau",
                            VowelLength = pauseMoraElement.GetProperty("vowelLength").GetSingle(),
                            Pitch = pauseMoraElement.GetProperty("pitch").GetSingle()
                        };

                        accentPhrase.PauseMora = pauseMora;
                    }


                    JsonElement morasElement = accentPhraseElement.GetProperty("moras");

                    foreach (JsonElement mora in morasElement.EnumerateArray())
                    {
                        string? consonant = mora.TryGetProperty("consonant", out JsonElement consonantElement)
                            ? consonantElement.GetString()
                            : null;

                        float? consonantLength = mora.TryGetProperty("consonantLength", out JsonElement consonantLengthElement)
                            ? consonantLengthElement.GetSingle()
                            : null;

                        accentPhrase.Moras.Add(new Mora(
                            mora.GetProperty("text").GetString() ?? "",
                            mora.GetProperty("vowel").GetString() ?? "",
                            mora.GetProperty("vowelLength").GetSingle(),
                            mora.GetProperty("pitch").GetSingle(),
                            consonant,
                            consonantLength
                        ));
                    }

                    item.AccentPhrases.Add(accentPhrase);
                }

                audioItems.Add(item);
            }

            return audioItems;
        }
    }
}
