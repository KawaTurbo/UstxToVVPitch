using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.IO;

namespace UstxToVVPitch.Services
{
    internal class VvprojReader
    {
        // JSONの構造を直接参照することで、
        // 必要な情報だけを取り出せるようにする。
        public static JsonDocument Read(string filePath)
        {
            string json = File.ReadAllText(filePath);

            JsonDocument document = JsonDocument.Parse(json);

            return document;
        }
    }
}
