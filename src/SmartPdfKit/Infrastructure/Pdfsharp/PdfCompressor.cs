using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SkiaSharp;
using SmartPdfKit.Models;

namespace SmartPdfKit.Infrastructure.Pdfsharp
{
	/// <summary>
	/// Reduces the size of an open PDF document.
	/// </summary>
	internal static class PdfCompressor
	{
		private const int MaxSignatureDepth = 6;

		public static void Compress(PdfDocument document, CompressOptions options, CancellationToken cancellationToken)
		{
			document.Options.CompressContentStreams = options.CompressContentStreams;
			document.Options.FlateEncodeMode = PdfFlateEncodeMode.BestCompression;
			document.Options.UseFlateDecoderForJpegImages = PdfUseFlateDecoderForJpegImages.Never;

			var dictionaries = document.Internals.GetAllObjects().OfType<PdfDictionary>().ToList();

			RemovePrivateData(document, dictionaries, options.RemoveMetadata);

			// Duplicates go first so that they are not recompressed for nothing.
			DeduplicateImages(dictionaries, cancellationToken);

			if (options.ImageQuality > 0)
			{
				RecompressImages(dictionaries, options.ImageQuality.Value, options.MaxImageDimension, cancellationToken);
			}

			if (options.CompressContentStreams)
			{
				foreach (var dictionary in dictionaries)
				{
					cancellationToken.ThrowIfCancellationRequested();
					// XMP metadata stays readable for tools that search files for it.
					if (dictionary.Stream != null && GetName(dictionary, "/Type") != "/Metadata")
					{
						dictionary.Stream.Zip();
					}
				}
			}
		}

		private static void RemovePrivateData(PdfDocument document, List<PdfDictionary> dictionaries, bool removeMetadata)
		{
			if (removeMetadata)
			{
				// Everything but the dates, including the original producer and custom entries.
				var info = document.Info.Elements;
				foreach (var key in info.Keys.Where(key => key != "/CreationDate" && key != "/ModDate").ToList())
				{
					info.Remove(key);
				}

				// Tagged structure and the marker that announces it belong together.
				var catalog = document.Internals.Catalog.Elements;
				catalog.Remove("/StructTreeRoot");
				catalog.Remove("/MarkInfo");
			}

			foreach (var dictionary in dictionaries)
			{
				// Private data of the authoring application (e.g. Illustrator) and thumbnails, which viewers create themselves.
				dictionary.Elements.Remove("/PieceInfo");
				if (dictionary is PdfPage)
				{
					dictionary.Elements.Remove("/Thumb");
				}
				if (removeMetadata)
				{
					dictionary.Elements.Remove("/Metadata");
				}
			}
		}

		#region Image deduplication

		private static void DeduplicateImages(List<PdfDictionary> dictionaries, CancellationToken cancellationToken)
		{
			var replacements = new Dictionary<PdfObjectID, PdfReference>();

			// Only images with equally long streams can be equal, so most images never have to be hashed.
			var candidates = dictionaries
				.Where(dictionary => IsImage(dictionary) && dictionary.Reference != null && dictionary.Stream?.Value?.Length > 0)
				.GroupBy(image => image.Stream.Value.Length)
				.Where(group => group.Skip(1).Any());

			foreach (var group in candidates)
			{
				var originals = new Dictionary<string, PdfReference>(StringComparer.Ordinal);
				foreach (var image in group)
				{
					cancellationToken.ThrowIfCancellationRequested();
					string signature = GetSignature(image);
					if (originals.TryGetValue(signature, out var original))
					{
						replacements[image.Reference!.ObjectID] = original;
					}
					else
					{
						originals[signature] = image.Reference!;
					}
				}
			}

			if (replacements.Count == 0)
			{
				return;
			}

			// Pages, forms and patterns name their images in /Resources, which is either inline or an object of its own.
			// PDFsharp drops the duplicates on save because nothing refers to them anymore.
			foreach (var dictionary in dictionaries)
			{
				RedirectImages(dictionary, replacements);
				if (dictionary.Elements["/Resources"] is PdfDictionary resources)
				{
					RedirectImages(resources, replacements);
				}
			}
		}

		private static void RedirectImages(PdfDictionary resources, Dictionary<PdfObjectID, PdfReference> replacements)
		{
			if (!(Resolve(resources.Elements["/XObject"]) is PdfDictionary xObjects))
			{
				return;
			}

			foreach (var key in xObjects.Elements.Keys.ToList())
			{
				if (xObjects.Elements[key] is PdfReference reference && replacements.TryGetValue(reference.ObjectID, out var original))
				{
					xObjects.Elements[key] = original;
				}
			}
		}

		/// <summary>
		/// Describes an image completely: its data and everything that affects how the data is interpreted.
		/// </summary>
		private static string GetSignature(PdfDictionary image)
		{
			var signature = new StringBuilder();
			AppendSignature(signature, image, 0);
			return signature.ToString();
		}

		private static void AppendSignature(StringBuilder signature, PdfItem? item, int depth)
		{
			if (item is PdfReference reference)
			{
				if (depth >= MaxSignatureDepth)
				{
					signature.Append(reference.ObjectID.ToString());
					return;
				}
				item = reference.Value;
			}

			switch (item)
			{
				case PdfDictionary dictionary:
					signature.Append("<<");
					foreach (var key in dictionary.Elements.Keys.OrderBy(key => key, StringComparer.Ordinal))
					{
						// /Name is an obsolete label and /Length is covered by the data.
						if (key != "/Length" && key != "/Name")
						{
							signature.Append(key).Append(' ');
							AppendSignature(signature, dictionary.Elements[key], depth + 1);
						}
					}
					if (dictionary.Stream?.Value is byte[] data)
					{
						signature.Append("stream ").Append(data.Length).Append(' ').Append(ComputeHash(data));
					}
					signature.Append(">>");
					break;

				case PdfArray array:
					signature.Append('[');
					foreach (var element in array.Elements)
					{
						AppendSignature(signature, element, depth + 1);
						signature.Append(' ');
					}
					signature.Append(']');
					break;

				case PdfString text:
					signature.Append('(').Append(text.Value.Length).Append(':').Append(text.Value).Append(')');
					break;

				default:
					signature.Append(Convert.ToString(item, CultureInfo.InvariantCulture)).Append(' ');
					break;
			}
		}

		private static string ComputeHash(byte[] data)
		{
#if NET
			return Convert.ToBase64String(SHA256.HashData(data));
#else
			using (var sha256 = SHA256.Create())
			{
				return Convert.ToBase64String(sha256.ComputeHash(data));
			}
#endif
		}

		#endregion

		#region Image recompression

		private static void RecompressImages(List<PdfDictionary> dictionaries, int quality, int maxDimension, CancellationToken cancellationToken)
		{
			// Masks control transparency, where JPEG artifacts show up as visible halos.
			var masks = new HashSet<PdfObjectID>();
			foreach (var dictionary in dictionaries)
			{
				foreach (var key in new[] { "/SMask", "/Mask" })
				{
					if (dictionary.Elements[key] is PdfReference mask)
					{
						masks.Add(mask.ObjectID);
					}
				}
			}

			var images = dictionaries
				.Where(dictionary => IsImage(dictionary) && dictionary.Stream != null && (dictionary.Reference == null || !masks.Contains(dictionary.Reference.ObjectID)))
				.ToList();
			var results = new EncodedImage?[images.Count];

			// Decoding and encoding is independent per image. The limit bounds memory: each worker holds an uncompressed image.
			var parallelOptions = new ParallelOptions
			{
				CancellationToken = cancellationToken,
				MaxDegreeOfParallelism = Math.Max(1, Math.Min(Environment.ProcessorCount, 4))
			};
			Parallel.For(0, images.Count, parallelOptions, i =>
			{
				try
				{
					results[i] = Encode(images[i], quality, maxDimension);
				}
				catch (Exception ex) when (!(ex is OperationCanceledException))
				{
					// Unsupported or damaged image: keep the original.
				}
			});

			// The document itself is not thread-safe, so it is only changed here.
			for (int i = 0; i < images.Count; i++)
			{
				if (results[i] is EncodedImage result && result.Data.Length < images[i].Stream.Value.Length)
				{
					var elements = images[i].Elements;
					elements["/Filter"] = new PdfName("/DCTDecode");
					elements.Remove("/DecodeParms");
					elements["/Width"] = new PdfInteger(result.Width);
					elements["/Height"] = new PdfInteger(result.Height);
					elements["/BitsPerComponent"] = new PdfInteger(8);
					if (result.ColorSpace != null)
					{
						elements["/ColorSpace"] = result.ColorSpace;
					}
					images[i].Stream.Value = result.Data;
					elements["/Length"] = new PdfInteger(result.Data.Length);
				}
			}
		}

		private static EncodedImage? Encode(PdfDictionary image, int quality, int maxDimension)
		{
			var elements = image.Elements;

			// The meaning of these entries depends on the exact original sample values.
			if (elements["/Decode"] != null
				|| Resolve(elements["/Mask"]) is PdfArray
				|| (Resolve(elements["/SMask"]) as PdfDictionary)?.Elements["/Matte"] != null)
			{
				return null;
			}

			var colorSpace = ImageColorSpace.TryParse(elements["/ColorSpace"]);
			if (colorSpace == null || !TryGetEncoding(image, out bool isJpeg))
			{
				return null;
			}

			using var bitmap = isJpeg
				? DecodeJpeg(image.Stream.UnfilteredValue, colorSpace)
				: DecodeRaw(image, colorSpace);
			if (bitmap == null)
			{
				return null;
			}

			int largest = Math.Max(bitmap.Width, bitmap.Height);
			if (maxDimension <= 0 || largest <= maxDimension)
			{
				return Encode(bitmap, quality, colorSpace);
			}

			double ratio = (double)maxDimension / largest;
			var size = new SKImageInfo(
				Math.Max(1, (int)(bitmap.Width * ratio)),
				Math.Max(1, (int)(bitmap.Height * ratio)),
				bitmap.ColorType,
				bitmap.AlphaType);
			using var resized = bitmap.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			return resized == null ? null : Encode(resized, quality, colorSpace);
		}

		private static EncodedImage? Encode(SKBitmap bitmap, int quality, ImageColorSpace colorSpace)
		{
			using var pixmap = bitmap.PeekPixels();
			using var data = pixmap?.Encode(new SKJpegEncoderOptions(quality));
			return data == null
				? null
				: new EncodedImage(data.ToArray(), bitmap.Width, bitmap.Height, colorSpace.Palette == null ? null : colorSpace.BaseItem);
		}

		/// <summary>
		/// Determines whether the image data is a JPEG or raw samples. Returns false for any other format.
		/// </summary>
		private static bool TryGetEncoding(PdfDictionary image, out bool isJpeg)
		{
			isJpeg = false;
			var filter = Resolve(image.Elements["/Filter"]);
			if (filter == null)
			{
				return true;
			}

			var filters = filter is PdfArray array ? array.Elements.Select(Resolve).ToList() : new List<PdfItem?> { filter };
			for (int i = 0; i < filters.Count; i++)
			{
				switch ((filters[i] as PdfName)?.Value)
				{
					case "/FlateDecode":
					case "/Fl":
					case "/LZWDecode":
					case "/LZW":
					case "/ASCII85Decode":
					case "/A85":
					case "/ASCIIHexDecode":
					case "/AHx":
						break;
					case "/DCTDecode":
					case "/DCT":
						// A color transform given in the PDF is unknown to the JPEG decoder.
						if (i != filters.Count - 1 || image.Elements["/DecodeParms"] != null)
						{
							return false;
						}
						isJpeg = true;
						break;
					default:
						return false;
				}
			}
			return true;
		}

		private static SKBitmap? DecodeJpeg(byte[] jpeg, ImageColorSpace colorSpace)
		{
			if (colorSpace.Palette != null || GetJpegComponentCount(jpeg) != colorSpace.Components)
			{
				return null;
			}

			using var data = SKData.CreateCopy(jpeg);
			using var codec = SKCodec.Create(data);
			if (codec == null)
			{
				return null;
			}

			// No target color space: PDF readers ignore profiles inside the JPEG, so samples must not be converted.
			var bitmap = new SKBitmap(CreateInfo(codec.Info.Width, codec.Info.Height, colorSpace.Components));
			if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) == SKCodecResult.Success)
			{
				return bitmap;
			}
			bitmap.Dispose();
			return null;
		}

		private static SKBitmap? DecodeRaw(PdfDictionary image, ImageColorSpace colorSpace)
		{
			int width = image.Elements.GetInteger("/Width");
			int height = image.Elements.GetInteger("/Height");
			if (width <= 0 || height <= 0 || image.Elements.GetInteger("/BitsPerComponent") != 8)
			{
				return null;
			}

			byte[] samples = image.Stream.UnfilteredValue;
			int samplesPerPixel = colorSpace.Palette != null ? 1 : colorSpace.Components;
			long pixelCount = (long)width * height;
			if (pixelCount > int.MaxValue / 4 || samples.Length < pixelCount * samplesPerPixel)
			{
				return null;
			}

			var bitmap = new SKBitmap(CreateInfo(width, height, colorSpace.Components));
			if (bitmap.GetPixels() == IntPtr.Zero)
			{
				bitmap.Dispose();
				return null;
			}

			var pixels = bitmap.GetPixelSpan();
			int targetStride = bitmap.RowBytes;
			int sourceStride = width * samplesPerPixel;
			for (int y = 0; y < height; y++)
			{
				var source = new ReadOnlySpan<byte>(samples, y * sourceStride, sourceStride);
				var target = pixels.Slice(y * targetStride, width * bitmap.BytesPerPixel);
				if (colorSpace.Palette != null)
				{
					ExpandPalette(source, target, colorSpace.Palette, colorSpace.Components);
				}
				else if (colorSpace.Components == 1)
				{
					source.CopyTo(target);
				}
				else
				{
					ExpandRgb(source, target);
				}
			}
			return bitmap;
		}

		private static void ExpandRgb(ReadOnlySpan<byte> source, Span<byte> target)
		{
			for (int s = 0, t = 0; s + 2 < source.Length && t + 3 < target.Length; s += 3, t += 4)
			{
				target[t + 3] = 255;
				target[t + 2] = source[s + 2];
				target[t + 1] = source[s + 1];
				target[t] = source[s];
			}
		}

		private static void ExpandPalette(ReadOnlySpan<byte> source, Span<byte> target, byte[] palette, int components)
		{
			int lastIndex = palette.Length / components - 1;
			for (int x = 0; x < source.Length; x++)
			{
				int color = Math.Min(source[x], lastIndex) * components;
				if (components == 1)
				{
					target[x] = palette[color];
				}
				else
				{
					target[x * 4] = palette[color];
					target[x * 4 + 1] = palette[color + 1];
					target[x * 4 + 2] = palette[color + 2];
					target[x * 4 + 3] = 255;
				}
			}
		}

		private static SKImageInfo CreateInfo(int width, int height, int components)
		{
			return new SKImageInfo(width, height, components == 1 ? SKColorType.Gray8 : SKColorType.Rgba8888, SKAlphaType.Opaque);
		}

		/// <summary>
		/// Reads the number of color components from the JPEG frame header. Returns 0 if there is none.
		/// </summary>
		private static int GetJpegComponentCount(byte[] jpeg)
		{
			int position = 2;
			while (position + 9 < jpeg.Length)
			{
				if (jpeg[position] != 0xFF)
				{
					return 0;
				}
				int marker = jpeg[position + 1];
				if (marker == 0xFF)
				{
					position++; // Fill byte
					continue;
				}
				// SOF0 to SOF15, except DHT (C4), JPG (C8) and DAC (CC) which share the range.
				if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
				{
					return jpeg[position + 9];
				}
				position += 2 + ((jpeg[position + 2] << 8) | jpeg[position + 3]);
			}
			return 0;
		}

		#endregion

		private static bool IsImage(PdfDictionary dictionary) => GetName(dictionary, "/Subtype") == "/Image";

		private static string? GetName(PdfDictionary dictionary, string key) => (Resolve(dictionary.Elements[key]) as PdfName)?.Value;

		private static PdfItem? Resolve(PdfItem? item) => item is PdfReference reference ? reference.Value : item;

		private sealed class EncodedImage
		{
			public EncodedImage(byte[] data, int width, int height, PdfItem? colorSpace)
			{
				Data = data;
				Width = width;
				Height = height;
				ColorSpace = colorSpace;
			}

			public byte[] Data { get; }

			public int Width { get; }

			public int Height { get; }

			/// <summary>
			/// Gets the new color space, or null if the image keeps its color space.
			/// </summary>
			public PdfItem? ColorSpace { get; }
		}

		/// <summary>
		/// A gray or RGB color space, optionally indexed by a palette. Other color spaces, CMYK in particular,
		/// cannot be stored as JPEG by SkiaSharp without changing colors.
		/// </summary>
		private sealed class ImageColorSpace
		{
			private ImageColorSpace(PdfItem baseItem, int components, byte[]? palette)
			{
				BaseItem = baseItem;
				Components = components;
				Palette = palette;
			}

			public PdfItem BaseItem { get; }

			public int Components { get; }

			public byte[]? Palette { get; }

			public static ImageColorSpace? TryParse(PdfItem? item)
			{
				if (item == null)
				{
					return null;
				}

				if (Resolve(item) is PdfArray array && array.Elements.Count == 4 && IsName(array.Elements[0], "/Indexed", "/I"))
				{
					var baseItem = array.Elements[1];
					int components = GetComponents(baseItem);
					var palette = GetPalette(Resolve(array.Elements[3]));
					int colorCount = Resolve(array.Elements[2]) is PdfInteger highest ? highest.Value + 1 : 0;
					// A short palette means that it could not be read faithfully.
					return components == 0 || palette == null || colorCount <= 0 || palette.Length < colorCount * components
						? null
						: new ImageColorSpace(baseItem, components, palette);
				}

				int count = GetComponents(item);
				return count == 0 ? null : new ImageColorSpace(item, count, null);
			}

			private static int GetComponents(PdfItem? item)
			{
				item = Resolve(item);
				if (item is PdfArray array && array.Elements.Count > 0)
				{
					if (IsName(array.Elements[0], "/ICCBased", "/ICCBased") && array.Elements.Count > 1 && Resolve(array.Elements[1]) is PdfDictionary profile)
					{
						int count = profile.Elements.GetInteger("/N");
						return count == 1 || count == 3 ? count : 0;
					}
					item = Resolve(array.Elements[0]);
				}

				switch ((item as PdfName)?.Value)
				{
					case "/DeviceGray":
					case "/G":
					case "/CalGray":
						return 1;
					case "/DeviceRGB":
					case "/RGB":
					case "/CalRGB":
						return 3;
					default:
						return 0;
				}
			}

			private static byte[]? GetPalette(PdfItem? item)
			{
				switch (item)
				{
					case PdfString text:
						return text.Value.All(c => c <= 0xFF) ? text.Value.Select(c => (byte)c).ToArray() : null;
					case PdfDictionary dictionary when dictionary.Stream != null:
						return dictionary.Stream.UnfilteredValue;
					default:
						return null;
				}
			}

			private static bool IsName(PdfItem? item, string name, string abbreviation)
			{
				var value = (Resolve(item) as PdfName)?.Value;
				return value == name || value == abbreviation;
			}
		}
	}
}
