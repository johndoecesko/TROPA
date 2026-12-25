using System.IO.Compression;

namespace ServiceLib.Manager;

public static class ProtectedBackup
{
    private static ReadOnlySpan<byte> Magic => "TROPA01"u8;
    private const int Header = 7 + 16 + 12 + 16;
    private const int Limit = 128 * 1024 * 1024;

    private static byte[] Key(string password, ReadOnlySpan<byte> salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, 600000, HashAlgorithmName.SHA256, 32);

    internal static byte[] Transform(byte[] input, string password, bool encrypt)
    {
        if (password.Length < 12) throw new ArgumentException("Для копии нужно не менее 12 символов");
        if (input.Length > (encrypt ? Limit : Limit + Header) || (!encrypt && (input.Length <= Header || !input.AsSpan().StartsWith(Magic))))
            throw new InvalidDataException("Проверьте размер и формат копии");
        var envelope = encrypt ? new byte[Header + input.Length] : input;
        var plain = encrypt ? input : new byte[input.Length - Header];
        var salt = envelope.AsSpan(7, 16);
        var nonce = envelope.AsSpan(23, 12);
        var tag = envelope.AsSpan(35, 16);
        if (encrypt)
        {
            Magic.CopyTo(envelope);
            RandomNumberGenerator.Fill(salt);
            RandomNumberGenerator.Fill(nonce);
        }
        var key = Key(password, salt);
        try
        {
            using var aes = new AesGcm(key, 16);
            if (encrypt) aes.Encrypt(nonce, plain, envelope.AsSpan(Header), tag, Magic);
            else aes.Decrypt(nonce, envelope.AsSpan(Header), tag, plain, Magic);
            return encrypt ? envelope : plain;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static bool Allowed(string name) => name == Global.ConfigFileName || name == "guiNDB.db";

    public static void Save(string path, string password) => SaveFrom(Utils.GetConfigPath(), path, password);

    internal static void SaveFrom(string folder, string path, string password)
    {
        if (password.Length < 12) throw new ArgumentException("Для копии нужно не менее 12 символов");
        using var buffer = new MemoryStream();
        if (!File.Exists(Path.Combine(folder, "guiNDB.db"))) throw new InvalidDataException("Нет базы профилей");
        var temp = Path.Combine(Path.GetTempPath(), $"tropa-{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var db = new SQLite.SQLiteConnection(Path.Combine(folder, "guiNDB.db"), false))
                db.Execute("VACUUM INTO ?", temp);
            using var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true);
            zip.CreateEntryFromFile(Path.Combine(folder, Global.ConfigFileName), Global.ConfigFileName);
            zip.CreateEntryFromFile(temp, "guiNDB.db");
        }
        finally { File.Delete(temp); }
        var data = buffer.ToArray();
        try
        {
            Validate(data);
            var bytes = Transform(data, password, true);
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            output.Write(bytes);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    private static void Validate(byte[] data)
    {
        using var zip = new ZipArchive(new MemoryStream(data));
        if (zip.GetEntry(Global.ConfigFileName) == null || zip.GetEntry("guiNDB.db") == null || zip.Entries.Count != 2 ||
            zip.Entries.Any(e => !Allowed(e.FullName)) || zip.Entries.Sum(e => e.Length) > Limit ||
            zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
            throw new InvalidDataException("Неизвестный состав копии");
        foreach (var entry in zip.Entries)
        {
            using var source = entry.Open();
            source.CopyTo(Stream.Null);
        }
    }

    public static byte[] Read(string path, string password)
    {
        if (new FileInfo(path).Length > Limit + Header) throw new InvalidDataException();
        var data = Transform(File.ReadAllBytes(path), password, false);
        Validate(data);
        return data;
    }
}
