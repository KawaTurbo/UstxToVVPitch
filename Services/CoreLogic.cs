using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using UstxToVVPitch.Models;

namespace UstxToVVPitch.Services
{

    // 単に関数の呼び出し方法とかメモしてあるだけ
    internal sealed class CoreLogic
    {
        private readonly VvprojPitchProcessor vvprojPitchProcessor = new();

        /// <summary>
        /// ファイル読み込みとピッチ処理を分け、画面側から同じ処理を再利用できるようにする。
        /// </summary>

        public void Execute(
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
            vvprojPitchProcessor.Process(
                ustxData,
                trackIndex,
                vvprojectData,
                sourceVvprojPath,
                outputVvprojPath,
                selectedCandidateIndices,
                handleMismatch);
        }

    }
}
