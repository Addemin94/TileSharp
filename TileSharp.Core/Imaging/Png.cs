using System.Buffers.Binary;
using System.IO.Compression;

namespace TileSharp.Core.Imaging;

/// <summary>
/// Minimal PNG reader/writer in pure C#, so the desktop app, the browser app and the
/// tests all decode and encode identically. Reads every standard PNG: grayscale, RGB, palette,
/// grayscale+alpha and RGBA at any bit depth, with tRNS transparency, interlaced or not;
/// writes RGBA or RGB.
/// </summary>
public static class Png
{
	static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

	public static Image32 Decode(byte[] data)
	{
		if (data.Length < 8 || !data.AsSpan(0, 8).SequenceEqual(Signature))
			throw new InvalidDataException("Not a PNG file");
		int width = 0, height = 0, bitDepth = 0, colorType = 0, interlace = 0;
		byte[]? palette = null, transparency = null;
		using var idat = new MemoryStream();
		int pos = 8;
		while (pos + 8 <= data.Length)
		{
			int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
			string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
			var chunk = data.AsSpan(pos + 8, length);
			switch (type)
			{
				case "IHDR":
					width = BinaryPrimitives.ReadInt32BigEndian(chunk);
					height = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
					bitDepth = chunk[8];
					colorType = chunk[9];
					interlace = chunk[12];
					break;
				case "PLTE":
					palette = chunk.ToArray();
					break;
				case "tRNS":
					transparency = chunk.ToArray();
					break;
				case "IDAT":
					idat.Write(chunk);
					break;
				case "IEND":
					pos = data.Length;
					continue;
			}
			pos += 12 + length;
		}
		if (bitDepth is not (1 or 2 or 4 or 8 or 16) || (bitDepth < 8 && colorType is 2 or 4 or 6) || (bitDepth == 16 && colorType == 3))
			throw new NotSupportedException($"PNG bit depth {bitDepth} with color type {colorType} is not supported");
		int channels = colorType switch
		{
			0 => 1,
			2 => 3,
			3 => 1,
			4 => 2,
			6 => 4,
			_ => throw new NotSupportedException($"PNG color type {colorType} is not supported"),
		};

		idat.Position = 0;
		using var z = new ZLibStream(idat, CompressionMode.Decompress);
		using var raw = new MemoryStream();
		z.CopyTo(raw);
		var bytes = raw.GetBuffer();
		int available = (int)raw.Length;

		int bitsPerPixel = channels * bitDepth;
		int filterBpp = Math.Max(1, bitsPerPixel / 8);
		int maxSample = (1 << Math.Min(bitDepth, 8)) - 1;
		// tRNS for grayscale / RGB: one colour (raw sample values) that is fully transparent
		int[]? key = transparency != null && colorType is 0 or 2
			? Enumerable.Range(0, colorType == 0 ? 1 : 3).Select(i => 2 * i + 1 < transparency.Length ? transparency[2 * i] << 8 | transparency[2 * i + 1] : -1).ToArray()
			: null;

		// one pass, or Adam7's seven: (x start, y start, x step, y step)
		(int x0, int y0, int dx, int dy)[] passes = interlace == 0
			? [(0, 0, 1, 1)]
			: [(0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2)];
		var img = new Image32(width, height);
		int src = 0;
		var sample = new int[4];
		foreach (var (px0, py0, pdx, pdy) in passes)
		{
			int pw = (width - px0 + pdx - 1) / pdx, ph = (height - py0 + pdy - 1) / pdy;
			if (pw <= 0 || ph <= 0)
				continue;
			int stride = (pw * bitsPerPixel + 7) / 8;
			var prev = new byte[stride];
			var cur = new byte[stride];
			for (int row = 0; row < ph; row++)
			{
				if (src + 1 + stride > available)
					throw new InvalidDataException("PNG image data is truncated");
				byte filter = bytes[src++];
				Array.Copy(bytes, src, cur, 0, stride);
				src += stride;
				Unfilter(filter, cur, prev, filterBpp);
				for (int col = 0; col < pw; col++)
				{
					for (int c = 0; c < channels; c++)
						sample[c] = Sample(cur, col * channels + c, bitDepth);
					Rgba color;
					if (colorType == 3)
						color = PaletteColor(palette, transparency, sample[0]);
					else
					{
						bool keyed = key != null && Enumerable.Range(0, key.Length).All(i => key[i] == sample[i]);
						int Scale(int v) => bitDepth == 16 ? v >> 8 : bitDepth == 8 ? v : v * 255 / maxSample;
						color = colorType switch
						{
							0 => new Rgba((byte)Scale(sample[0]), (byte)Scale(sample[0]), (byte)Scale(sample[0]), keyed ? (byte)0 : (byte)255),
							2 => new Rgba((byte)Scale(sample[0]), (byte)Scale(sample[1]), (byte)Scale(sample[2]), keyed ? (byte)0 : (byte)255),
							4 => new Rgba((byte)Scale(sample[0]), (byte)Scale(sample[0]), (byte)Scale(sample[0]), (byte)Scale(sample[1])),
							_ => new Rgba((byte)Scale(sample[0]), (byte)Scale(sample[1]), (byte)Scale(sample[2]), (byte)Scale(sample[3])),
						};
					}
					img.Set(px0 + col * pdx, py0 + row * pdy, color);
				}
				(prev, cur) = (cur, prev);
			}
		}
		return img;
	}

	/// <summary>The n-th sample of a row, at any bit depth (16-bit samples come back whole).</summary>
	static int Sample(byte[] row, int n, int bitDepth) => bitDepth switch
	{
		8 => row[n],
		16 => row[2 * n] << 8 | row[2 * n + 1],
		_ => row[n * bitDepth / 8] >> (8 - bitDepth - n * bitDepth % 8) & ((1 << bitDepth) - 1),
	};

	static Rgba PaletteColor(byte[]? palette, byte[]? trns, int index)
	{
		if (palette == null || index * 3 + 2 >= palette.Length)
			return Rgba.Transparent;
		byte a = trns != null && index < trns.Length ? trns[index] : (byte)255;
		return new Rgba(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], a);
	}

	static void Unfilter(byte filter, byte[] cur, byte[] prev, int bpp)
	{
		switch (filter)
		{
			case 0:
				return;
			case 1:
				for (int i = bpp; i < cur.Length; i++)
					cur[i] += cur[i - bpp];
				return;
			case 2:
				for (int i = 0; i < cur.Length; i++)
					cur[i] += prev[i];
				return;
			case 3:
				for (int i = 0; i < cur.Length; i++)
					cur[i] += (byte)(((i >= bpp ? cur[i - bpp] : 0) + prev[i]) / 2);
				return;
			case 4:
				for (int i = 0; i < cur.Length; i++)
				{
					int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
					int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
					cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
				}
				return;
			default:
				throw new InvalidDataException($"Unknown PNG filter {filter}");
		}
	}

	/// <summary>Encodes an image; <paramref name="alpha"/> = false writes RGB (smaller, for opaque ground).</summary>
	public static byte[] Encode(Image32 img, bool alpha = true, CompressionLevel level = CompressionLevel.Optimal)
	{
		int channels = alpha ? 4 : 3;
		int stride = img.Width * channels;
		using var raw = new MemoryStream();
		using (var z = new ZLibStream(raw, level, leaveOpen: true))
		{
			var row = new byte[stride + 1];
			var prevRow = new byte[stride];
			var line = new byte[stride];
			for (int y = 0; y < img.Height; y++)
			{
				for (int x = 0; x < img.Width; x++)
				{
					int s = (y * img.Width + x) * 4, d = x * channels;
					line[d] = img.Pixels[s];
					line[d + 1] = img.Pixels[s + 1];
					line[d + 2] = img.Pixels[s + 2];
					if (alpha)
						line[d + 3] = img.Pixels[s + 3];
				}
				// "Up" filter: cheap and compresses large flat-ish images well
				row[0] = 2;
				for (int i = 0; i < stride; i++)
					row[i + 1] = (byte)(line[i] - prevRow[i]);
				z.Write(row);
				(prevRow, line) = (line, prevRow);
			}
		}

		using var png = new MemoryStream();
		png.Write(Signature);
		var ihdr = new byte[13];
		BinaryPrimitives.WriteInt32BigEndian(ihdr, img.Width);
		BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), img.Height);
		ihdr[8] = 8;
		ihdr[9] = (byte)(alpha ? 6 : 2);
		WriteChunk(png, "IHDR", ihdr);
		WriteChunk(png, "IDAT", raw.ToArray());
		WriteChunk(png, "IEND", Array.Empty<byte>());
		return png.ToArray();
	}

	static void WriteChunk(Stream s, string type, byte[] data)
	{
		Span<byte> len = stackalloc byte[4];
		BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
		s.Write(len);
		var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
		s.Write(typeBytes);
		s.Write(data);
		uint crc = Crc32(typeBytes, 0xFFFFFFFF);
		crc = Crc32(data, crc) ^ 0xFFFFFFFF;
		BinaryPrimitives.WriteUInt32BigEndian(len, crc);
		s.Write(len);
	}

	static uint[]? _crcTable;

	static uint Crc32(byte[] data, uint crc)
	{
		_crcTable ??= Enumerable.Range(0, 256).Select(n =>
		{
			uint c = (uint)n;
			for (int k = 0; k < 8; k++)
				c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
			return c;
		}).ToArray();
		foreach (var b in data)
			crc = _crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
		return crc;
	}
}
