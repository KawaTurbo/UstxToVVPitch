using System;
using System.Collections.Generic;
using System.Text;
using static UstxToVVPitch.Services.NotesExtractor;
using static UstxToVVPitch.Models.UstxData;

namespace UstxToVVPitch.Services
{
    public class TimedNote(
        double restBefore,
        double startSeconds,
        double endSeconds,
        string lyric,
        float pitch
        )
    {
        public double RestBefore { get; set; } = restBefore;
        public double StartSeconds { get; set; } = startSeconds;
        public double EndSeconds { get; set; } = endSeconds;
        public string Lyric { get; set; } = lyric;
        public float Pitch { get; set; } = pitch;
    }

    class TempoConverter(List<Tempo> tempos)
    {
        private const int TICKS_PER_QUARTER_NOTE = 480;

        private readonly List<Tempo> _tempos = tempos
                .OrderBy(tempo => tempo.Position)
                .ToList();

        // ノートを時間情報に変換し、直前のノートとの時間差を休符として保持する
        public List<TimedNote> ConvertToTimedNotes(List<NoteEvent> notes)
        {
            var timedNotes = new List<TimedNote>();

            double previousEndSeconds = 0.0;

            foreach (var note in notes)
            {
                double startSeconds = TickToSeconds(note.StartTick);

                double endSeconds = TickToSeconds(note.StartTick + note.Duration);

                double restBefore = Math.Max(
                    0.0,
                    startSeconds - previousEndSeconds);

                float pitch = ToneToPitch(note.Tone);

                timedNotes.Add(new TimedNote
                (
                    restBefore,
                    startSeconds,
                    endSeconds,
                    note.Lyric,
                    pitch
                ));

                previousEndSeconds = endSeconds;
            }

            return timedNotes;
        }

        // テンポ変更を考慮してtick位置を秒に変換する
        public double TickToSeconds(int tick)
        {
            double seconds = 0.0;
            int currentTick = 0;
            double currentBpm = _tempos[0].Bpm;

            foreach (var tempo in _tempos)
            {
                if (tempo.Position >= tick)
                {
                    break;
                }

                int deltaTick = tempo.Position - currentTick;

                seconds += deltaTick / (double)TICKS_PER_QUARTER_NOTE * 60.0 / currentBpm;

                currentTick = tempo.Position;
                currentBpm = tempo.Bpm;
            }

            int remainingTick = tick - currentTick;

            seconds += remainingTick / (double)TICKS_PER_QUARTER_NOTE * 60.0 / currentBpm;

            return seconds;
        }

        public static float ToneToPitch(int tone)
        {
            // MIDIノート番号を周波数に変換する
            // A4 = 440Hz, MIDIノート番号 = 69
            return (float) Math.Log(440.0 * Math.Pow(2.0, (tone - 69) / 12.0));
        }
    }
}
