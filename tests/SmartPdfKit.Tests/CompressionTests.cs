using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SkiaSharp;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Models;

namespace SmartPdfKit.Tests
{
	public class CompressionTests
	{
		private readonly PdfsharpProcessor _processor = new();

		private static SKColor Photo(int x, int y) => new((byte)(x * 255 / 400), (byte)(y * 255 / 400), (byte)(128 + 60 * Math.Sin((x + y) / 15.0)));

		private static List<PdfDictionary> GetImages(PdfDocument document) => document.Internals.GetAllObjects()
			.OfType<PdfDictionary>()
			.Where(dictionary => (dictionary.Elements["/Subtype"] as PdfName)?.Value == "/Image")
			.ToList();

		/// <summary>
		/// Creates a page that draws one image, given as a raw PDF image object, on the whole page.
		/// </summary>
		private static PdfDocument CreateImagePage(params (byte[] Data, Action<PdfDictionary> Setup)[] images)
		{
			var document = new PdfDocument();
			var page = document.AddPage();
			page.Width = page.Height = XUnit.FromPoint(400);
			var xObjects = new PdfDictionary(document);
			var resources = new PdfDictionary(document);
			resources.Elements["/XObject"] = xObjects;
			page.Elements["/Resources"] = resources;

			string content = "";
			for (int i = 0; i < images.Length; i++)
			{
				var image = new PdfDictionary(document);
				image.Elements.SetName("/Type", "/XObject");
				image.Elements.SetName("/Subtype", "/Image");
				image.Elements.SetInteger("/BitsPerComponent", 8);
				image.CreateStream(images[i].Data);
				images[i].Setup(image);
				document.Internals.AddObject(image);
				xObjects.Elements["/Im" + i] = image.Reference!;
				content += $"q 400 0 0 400 0 0 cm /Im{i} Do Q\n";
			}

			var contents = new PdfDictionary(document);
			contents.CreateStream(System.Text.Encoding.ASCII.GetBytes(content));
			document.Internals.AddObject(contents);
			page.Elements["/Contents"] = contents.Reference!;
			return document;
		}

		private static Action<PdfDictionary> Describe(int width, int height, PdfItem colorSpace, string? filter = null) => image =>
		{
			image.Elements.SetInteger("/Width", width);
			image.Elements.SetInteger("/Height", height);
			image.Elements["/ColorSpace"] = colorSpace;
			if (filter != null)
			{
				image.Elements.SetName("/Filter", filter);
			}
		};

		private static byte[] CreateSamples(int components)
		{
			var samples = new byte[400 * 400 * components];
			for (int i = 0; i < 400 * 400; i++)
			{
				var color = Photo(i % 400, i / 400);
				samples[i * components] = color.Red;
				if (components == 3)
				{
					samples[i * 3 + 1] = color.Green;
					samples[i * 3 + 2] = color.Blue;
				}
			}
			return samples;
		}

		private async Task<PdfDocument> AssertCompressesFaithfullyAsync(MemoryStream source, CompressOptions? options = null)
		{
			using var compressed = await _processor.CompressAsync(source, options ?? new CompressOptions());
			Assert.True(compressed.Length < source.Length, $"{compressed.Length} is not smaller than {source.Length}");

			using var before = await TestDocuments.RenderAsync(source);
			using var after = await TestDocuments.RenderAsync(compressed);
			Assert.InRange(TestDocuments.Difference(before, after), 0, 4);
			return TestDocuments.Reopen(compressed);
		}

		[Fact]
		public async Task Compress_RgbImage_LooksTheSame()
		{
			using var source = CreateImagePage((CreateSamples(3), Describe(400, 400, new PdfName("/DeviceRGB")))).ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source);
			Assert.Equal("/DCTDecode", GetImages(result).Single().Elements.GetName("/Filter"));
		}

		[Fact]
		public async Task Compress_RawGrayImage_StaysGray()
		{
			using var source = CreateImagePage((CreateSamples(1), Describe(400, 400, new PdfName("/DeviceGray")))).ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source);
			Assert.Equal("/DeviceGray", GetImages(result).Single().Elements.GetName("/ColorSpace"));
		}

		[Fact]
		public async Task Compress_GrayJpeg_StaysGray()
		{
			byte[] jpeg = TestDocuments.EncodeImage(1200, 1200, (x, y) => new SKColor((byte)(x / 5), (byte)(x / 5), (byte)(x / 5)), SKEncodedImageFormat.Jpeg, SKColorType.Gray8);
			using var source = CreateImagePage((jpeg, Describe(1200, 1200, new PdfName("/DeviceGray"), "/DCTDecode"))).ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source, new CompressOptions { MaxImageDimension = 600 });

			var image = GetImages(result).Single();
			Assert.Equal("/DeviceGray", image.Elements.GetName("/ColorSpace"));
			Assert.Equal(600, image.Elements.GetInteger("/Width"));
		}

		[Fact]
		public async Task Compress_IccBasedImage_KeepsItsColorSpace()
		{
			var document = CreateImagePage((CreateSamples(3), Describe(400, 400, new PdfName("/DeviceRGB"))));
			var profile = new PdfDictionary(document);
			profile.CreateStream(new byte[] { 1, 2, 3 }); // Readers use the alternate color space when they cannot read the profile.
			profile.Elements.SetName("/Alternate", "/DeviceRGB");
			profile.Elements.SetInteger("/N", 3);
			document.Internals.AddObject(profile);
			GetImages(document).Single().Elements["/ColorSpace"] = new PdfArray(document, new PdfName("/ICCBased"), profile.Reference!);

			using var source = document.ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source);
			var image = GetImages(result).Single();
			Assert.Equal("/DCTDecode", image.Elements.GetName("/Filter"));
			Assert.IsType<PdfArray>(image.Elements["/ColorSpace"], exactMatch: false);
		}

		[Fact]
		public async Task Compress_IndexedImage_ResolvesPalette()
		{
			var palette = new char[256 * 3];
			for (int i = 0; i < 256; i++)
			{
				palette[i * 3] = (char)i;
				palette[i * 3 + 1] = (char)(255 - i);
				palette[i * 3 + 2] = (char)(i / 2);
			}
			var document = CreateImagePage((CreateSamples(1), Describe(400, 400, new PdfName("/DeviceGray"))));
			GetImages(document).Single().Elements["/ColorSpace"] = new PdfArray(document,
				new PdfName("/Indexed"), new PdfName("/DeviceRGB"), new PdfInteger(255), new PdfString(new string(palette), PdfStringEncoding.RawEncoding));

			using var source = document.ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source);
			Assert.Equal("/DeviceRGB", GetImages(result).Single().Elements.GetName("/ColorSpace"));
		}

		[Fact]
		public async Task Compress_TransparentImage_LeavesMaskAlone()
		{
			// A noisy mask, which would become smaller as a JPEG.
			byte[] png = TestDocuments.EncodeImage(400, 400, (x, y) => Photo(x, y).WithAlpha((byte)((x * 31 + y * 17) % 256)), SKEncodedImageFormat.Png);
			using var source = (MemoryStream)await _processor.ImageToPdfAsync(new[] { new MemoryStream(png) }, new ImageToPdfOptions());
			using var compressed = await _processor.CompressAsync(source, new CompressOptions());

			using var result = TestDocuments.Reopen(compressed);
			var image = GetImages(result).Single(i => i.Elements["/SMask"] != null);
			var mask = (PdfDictionary)((PdfReference)image.Elements["/SMask"]!).Value;
			Assert.Equal("/DCTDecode", image.Elements.GetName("/Filter"));
			Assert.Equal("/DeviceGray", mask.Elements.GetName("/ColorSpace"));
			Assert.NotEqual("/DCTDecode", mask.Elements.GetName("/Filter"));
		}

		[Fact]
		public async Task Compress_CmykImage_IsNotTouched()
		{
			using var source = CreateImagePage((new byte[400 * 400 * 4], Describe(400, 400, new PdfName("/DeviceCMYK")))).ToStream();
			using var compressed = await _processor.CompressAsync(source, new CompressOptions());
			using var result = TestDocuments.Reopen(compressed);
			Assert.Equal("/DeviceCMYK", GetImages(result).Single().Elements.GetName("/ColorSpace"));
		}

		[Fact]
		public async Task Compress_IdenticalImages_AreStoredOnce()
		{
			var image = (CreateSamples(3), Describe(400, 400, new PdfName("/DeviceRGB")));
			using var source = CreateImagePage(image, image).ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source, new CompressOptions { ImageQuality = null });
			Assert.Single(GetImages(result));
		}

		[Fact]
		public async Task Compress_EqualBytesWithDifferentShape_AreNotMerged()
		{
			var samples = CreateSamples(1);
			using var source = CreateImagePage(
				(samples, Describe(400, 400, new PdfName("/DeviceGray"))),
				(samples, Describe(800, 200, new PdfName("/DeviceGray")))).ToStream();
			using var compressed = await _processor.CompressAsync(source, new CompressOptions { ImageQuality = null });
			using var result = TestDocuments.Reopen(compressed);
			Assert.Equal(new[] { 400, 800 }, GetImages(result).Select(i => i.Elements.GetInteger("/Width")).Order());
		}

		[Fact]
		public async Task Compress_UncompressedContentStream_IsCompressed()
		{
			var document = TestDocuments.CreateColorGrid();
			document.Options.CompressContentStreams = false;
			using var source = document.ToStream();
			using var result = await AssertCompressesFaithfullyAsync(source);
		}

		[Fact]
		public async Task Compress_NothingToGain_ReturnsOriginal()
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var once = await _processor.CompressAsync(source, new CompressOptions());
			using var twice = await _processor.CompressAsync(once, new CompressOptions());
			Assert.True(once.Length <= source.Length);
			Assert.True(twice.Length <= once.Length);
		}

		[Fact]
		public async Task Compress_RemoveMetadata_RemovesEverythingButDates()
		{
			var document = TestDocuments.CreatePages(1);
			document.Info.Title = "Secret title";
			document.Info.Elements.SetString("/Department", "Secret department");
			document.Info.CreationDate = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local);
			using var source = document.ToStream();

			using var compressed = await _processor.CompressAsync(source, new CompressOptions { RemoveMetadata = true });
			using var result = TestDocuments.Reopen(compressed);
			Assert.Empty(result.Info.Title);
			Assert.False(result.Info.Elements.ContainsKey("/Department"));
			Assert.Equal(2020, result.Info.CreationDate.Year);
		}
	}
}
