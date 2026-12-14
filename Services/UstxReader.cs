using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using static UstxToVVPitch.Models.UstxData;
using UstxToVVPitch.Models;

namespace UstxToVVPitch.Services
{
    internal class UstxReader
    {
        private readonly IDeserializer deserializer;

        public UstxReader()
        {
            deserializer = new DeserializerBuilder()
                .IgnoreUnmatchedProperties()
                .Build();
        }

        // YAML の構造を Project クラスに対応させることで、
        // 後続の変換処理を型安全に実装できるようにする。
        public UstxData Read(string filePath)
        {
            string yaml = File.ReadAllText(filePath);

            UstxData ustxData = deserializer.Deserialize<UstxData>(yaml);

            return ustxData;
        }
    }
}
