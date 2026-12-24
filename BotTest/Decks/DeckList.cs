using System.Buffers.Binary;
using System.IO.Compression;

namespace BotTest.Decks;

public sealed record DeckList(int[] Main, int[] Extra, int[] Side, int Cover = 0)
{
    public IEnumerable<int> Cards() => Main.Concat(Extra).Concat(Side);
    public void Check()
    {
        if (Main == null || Extra == null || Side == null || Cards().Count() > 120 || Cover < 0 ||
            Cards().Any(id => id <= 0 || id > 999999999))
            throw new ArgumentException("Lista inválida. Confira os códigos das cartas e o tamanho do deck.");
    }

    static byte[] Bytes(string value)
    {
        string b64 = value.Trim().Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b64.PadRight((b64.Length + 3) / 4 * 4, '='));
    }

    static int[] Ids(byte[] raw)
    {
        if (raw.Length % 4 != 0) throw new FormatException();
        return Enumerable.Range(0, raw.Length / 4).Select(i => BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(i * 4))).ToArray();
    }

    public static DeckList Parse(string code, Func<int, bool> extra)
    {
        code = code.Trim();
        if (code.Length is 0 or > 4096) throw new FormatException();
        DeckList list;
        if (code.StartsWith("ydke://", StringComparison.OrdinalIgnoreCase))
        {
            var parts = code[7..].Split('!');
            if (parts.Length != 4 || parts[3] != "") throw new FormatException();
            list = new(Ids(Bytes(parts[0])), Ids(Bytes(parts[1])), Ids(Bytes(parts[2])));
        }
        else
        {
            using var stream = new DeflateStream(new MemoryStream(Bytes(code)), CompressionMode.Decompress);
            var raw = new byte[2 + 121 * 4 + 1];
            int size = stream.ReadAtLeast(raw, raw.Length, throwOnEndOfStream: false);
            if (size < 6 || size != 2 + (raw[0] + raw[1] + 1) * 4) throw new FormatException();
            var ids = Ids(raw[2..size]);
            var combined = ids.Take(raw[0]).ToArray();
            list = new(combined.Where(i => !extra(i)).ToArray(), combined.Where(extra).ToArray(), ids[raw[0]..^1], ids[^1]);
        }
        list.Check();
        if (!list.Cards().Any()) throw new FormatException();
        return list;
    }

    static byte[] Pack(IEnumerable<int> ids)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        foreach (var id in ids) writer.Write(id);
        return output.ToArray();
    }

    public string Ydke() => "ydke://" + string.Concat(new[] { Main, Extra, Side }.Select(ids => Convert.ToBase64String(Pack(ids)) + "!"));
    public string Omega()
    {
        Check();
        using var output = new MemoryStream();
        using (var compressor = new DeflateStream(output, CompressionLevel.Optimal, true))
        {
            compressor.WriteByte((byte)(Main.Length + Extra.Length));
            compressor.WriteByte((byte)Side.Length);
            compressor.Write(Pack(Cards().Append(Cover > 0 && Cards().Contains(Cover) ? Cover : Cards().FirstOrDefault())));
        }
        return Convert.ToBase64String(output.ToArray());
    }
}
