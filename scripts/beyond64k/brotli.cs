using System.IO.Compression;
byte[] data = File.ReadAllBytes(args[0]);
using var enc = new BrotliEncoder(11, 24);
byte[] outb = new byte[data.Length + 1024];
enc.Compress(data, outb, out int consumed, out int written, isFinalBlock: true);
File.WriteAllBytes(args[1], outb.AsSpan(0, written).ToArray());
Console.WriteLine($"{data.Length} -> {written}");
