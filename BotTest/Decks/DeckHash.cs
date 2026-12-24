using System.IO.Compression;

namespace BotTest.Decks
{
    /// <summary>
    /// Omega deck export code ("DeckHash"): base64 of a raw deflate stream holding
    /// [main+extra count byte, side count byte, int32 ids main..extra..side, int32 cover card].
    /// </summary>
    public static class DeckHash
    {
        public sealed record Decoded(IReadOnlyList<int> MainAndExtra, IReadOnlyList<int> Side);

        public static byte[] Inflate(string hash)
        {
            using var input = new MemoryStream(Convert.FromBase64String(hash));
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            deflate.CopyTo(output);
            return output.ToArray();
        }

        public static Decoded Decode(string hash)
        {
            var raw = Inflate(hash);
            int mainExtra = raw[0], side = raw[1];
            var ids = new List<int>();
            for (int offset = 2; offset + 4 <= raw.Length; offset += 4)
                ids.Add(BitConverter.ToInt32(raw, offset));
            return new Decoded(ids.Take(mainExtra).ToList(), ids.Skip(mainExtra).Take(side).ToList());
        }
    }
}
