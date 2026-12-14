using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UstxToVVPitch.Services
{
    /// <summary>
    /// audioKeyと表示テキストを対応付けて保持する。
    /// </summary>
    internal sealed class AudioItemText
    {
        public string AudioKey { get; init; } = "";
        public string Text { get; init; } = "";
    }

    internal sealed class AudioItemsExtractor
    {
        /// <summary>
        /// audioKeysの順序とaudioItemsの対応を保ち、照合に使うテキストを抽出する。
        /// </summary>
        public List<AudioItemText> ExtractAudioItems(JsonDocument vvprojectData)
        {
            ArgumentNullException.ThrowIfNull(vvprojectData);

            var audioItems = new List<AudioItemText>();
            JsonElement talk = vvprojectData.RootElement.GetProperty("talk");
            JsonElement audioKeys = talk.GetProperty("audioKeys");
            JsonElement audioItemsElement = talk.GetProperty("audioItems");

            foreach (JsonElement audioKeyElement in audioKeys.EnumerateArray())
            {
                string audioKey = audioKeyElement.GetString()
                    ?? throw new JsonException("Audio key is null");

                JsonElement audioItem = audioItemsElement.GetProperty(audioKey);
                string text = audioItem.GetProperty("text").GetString() ?? "";

                audioItems.Add(new AudioItemText
                {
                    AudioKey = audioKey,
                    Text = text
                });
            }

            return audioItems;
        }
    }
}
