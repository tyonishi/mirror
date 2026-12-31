using Mirror.Probe;

internal static class AesCtrSelfTest
{
    internal static void Run()
    {
        // NIST SP 800-38A F.5.1 / F.5.2, CTR-AES128
        byte[] key = Convert.FromHexString("2b7e151628aed2a6abf7158809cf4f3c");
        byte[] iv = Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
        byte[] plain = Convert.FromHexString(
            "6bc1bee22e409f96e93d7e117393172a" + "ae2d8a571e03ac9c9eb76fac45af8e51" +
            "30c81c46a35ce411e5fbc1191a0a52ef" + "f69f2445df4f9b17ad2b417be66c3710");
        byte[] encrypted = Convert.FromHexString(
            "874d6191b620e3261bef6864990db6ce" + "9806f66b7970fdff8617187bb9fffdff" +
            "5ae4df3edbd5d35e5b4f09020db03eab" + "1e031dda2fbe03d1792170a0f3009cee");

        for (int split = 0; split <= plain.Length; split++)
        {
            using var ctr = new AesCtr(key, iv);
            byte[] data = plain.ToArray();
            ctr.Transform(data.AsSpan(0, split));
            ctr.Transform(Span<byte>.Empty);
            ctr.Transform(data.AsSpan(split));
            if (!data.SequenceEqual(encrypted))
                throw new InvalidDataException($"AES-CTR mismatch at split {split}.");
        }

        using var reverse = new AesCtr(key, iv);
        Array.Clear(key);
        Array.Clear(iv);
        for (int i = 0; i < encrypted.Length; i++) reverse.Transform(encrypted.AsSpan(i, 1));
        if (!encrypted.SequenceEqual(plain)) throw new InvalidDataException("AES-CTR byte stream mismatch.");

        reverse.Transform(plain.AsSpan(0, 1));
        reverse.Dispose();
        try
        {
            reverse.Transform(plain);
            throw new InvalidDataException("Disposed AES-CTR accepted input.");
        }
        catch (ObjectDisposedException) { }
        Console.WriteLine("PASS: NIST AES-CTR, 65 splits, empty input, bytewise decryption and disposal");
    }
}
