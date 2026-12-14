using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using UstxToVVPitch.Models;

namespace UstxToVVPitch.Services
{
    internal class NotesExtractor
    {
        public class NoteEvent
        {
            public int StartTick { get; set; }
            public int EndTick { get; set; }
            public int Duration { get; set; }
            public int Tone { get; set; }
            public string Lyric { get; set; } = "";
        }

        public static List<NoteEvent> ExtractNotes(UstxData ustxData, int trackIndex)
        {
            var notes = new List<NoteEvent>();

            if (ustxData.Tracks == null || trackIndex < 0 || trackIndex >= ustxData.Tracks.Count)
            {
                return notes;
            }

            if (ustxData.VoiceParts == null || ustxData.VoiceParts.Count == 0)
            {
                return notes;
            }

            foreach (var voicePart in ustxData.VoiceParts)
            {
                // 対象でないトラックのボイスパートはスキップする
                if (voicePart.TrackNo != trackIndex)
                {
                    continue;
                }

                if (voicePart.Notes == null)
                {
                    continue;
                }

                foreach (var note in voicePart.Notes)
                {
                    int startTick = note.Position + voicePart.Position;
                    int duration = note.Duration;
                    int endTick = startTick + duration;

                    notes.Add(new NoteEvent
                    {
                        StartTick = startTick,
                        EndTick = endTick,
                        Duration = duration,
                        Tone = note.Tone,
                        Lyric = note.Lyric ?? ""
                    });
                }
            }


            return notes
                .OrderBy(note => note.StartTick)
                .ToList();
        }
    }
}