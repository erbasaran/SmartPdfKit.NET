using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;
using SmartPdfKit.Infrastructure.Ocr;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Infrastructure.Rendering;
using SmartPdfKit.Infrastructure.Text;
using SmartPdfKit.Models;
using SmartPdfKit.Services;

namespace SmartPdfKit.Tests
{
	/// <summary>
	/// Creates and inspects real documents for tests that run the actual engines.
	/// </summary>
	internal static class TestDocuments
	{
		static TestDocuments()
		{
			// Registers the font resolver before any test draws text.
			RuntimeHelpers.RunClassConstructor(typeof(PdfsharpProcessor).TypeHandle);
		}

		public static PdfService CreateService()
		{
			var renderer = new PdfiumRenderer();
			return new PdfService(new PdfsharpProcessor(), renderer, new PdfPigTextExtractor(), NullLogger<PdfService>.Instance, new TesseractOcrProvider(renderer));
		}

		/// <summary>
		/// Creates pages that contain the text "Page1", "Page2" and so on.
		/// </summary>
		public static PdfDocument CreatePages(int count)
		{
			var document = new PdfDocument();
			for (int i = 1; i <= count; i++)
			{
				using var gfx = XGraphics.FromPdfPage(document.AddPage());
				gfx.DrawString($"Page{i}", new XFont("Arial", 20), XBrushes.Black, 50, 50);
			}
			return document;
		}

		/// <summary>
		/// Creates a 400 x 600 page covered with 20 x 20 squares of distinct colors.
		/// </summary>
		public static PdfDocument CreateColorGrid(int rotation = 0, PdfRectangle? mediaBox = null)
		{
			var document = new PdfDocument();
			var page = document.AddPage();
			page.Width = XUnit.FromPoint(400);
			page.Height = XUnit.FromPoint(600);
			using (var gfx = XGraphics.FromPdfPage(page))
			{
				for (int row = 0; row < 30; row++)
				{
					for (int column = 0; column < 20; column++)
					{
						gfx.DrawRectangle(new XSolidBrush(XColor.FromArgb(row * 8, column * 12, (row + column) % 2 * 200)), column * 20, row * 20, 20, 20);
					}
				}
			}
			if (mediaBox != null)
			{
				page.MediaBox = mediaBox;
			}
			page.Rotate = rotation;
			return document;
		}

		public static MemoryStream ToStream(this PdfDocument document)
		{
			var stream = new MemoryStream();
			document.Save(stream);
			stream.Position = 0;
			return stream;
		}

		public static PdfDocument Reopen(Stream stream, string? password = null)
		{
			stream.Position = 0;
			return password == null
				? PdfReader.Open(stream, PdfDocumentOpenMode.Modify)
				: PdfReader.Open(stream, password, PdfDocumentOpenMode.Modify);
		}

		public static async Task<string[]> ReadPageTextsAsync(Stream stream)
		{
			var text = await new PdfPigTextExtractor().ExtractTextAsync(stream, new TextExtractionOptions());
			return text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		}

		/// <summary>
		/// Renders the first page at 72 DPI, so that one pixel is one point.
		/// </summary>
		public static async Task<SKBitmap> RenderAsync(Stream stream, ImageFormat format = ImageFormat.Png)
		{
			var pages = await new PdfiumRenderer().RenderToImagesAsync(stream, new ImageConversionOptions { Dpi = 72, Format = format, Quality = 95 });
			return SKBitmap.Decode(pages.First());
		}

		/// <summary>
		/// Finds the bounds of all pixels that match a condition.
		/// </summary>
		public static SKRectI FindBounds(SKBitmap bitmap, Func<SKColor, bool> condition)
		{
			var pixels = bitmap.Pixels;
			var bounds = new SKRectI(int.MaxValue, int.MaxValue, -1, -1);
			for (int y = 0; y < bitmap.Height; y++)
			{
				for (int x = 0; x < bitmap.Width; x++)
				{
					if (condition(pixels[y * bitmap.Width + x]))
					{
						bounds = new SKRectI(Math.Min(bounds.Left, x), Math.Min(bounds.Top, y), Math.Max(bounds.Right, x), Math.Max(bounds.Bottom, y));
					}
				}
			}
			return bounds;
		}

		/// <summary>
		/// Gets the average difference per color channel (0 to 255) between two images of the same size.
		/// </summary>
		public static double Difference(SKBitmap expected, SKBitmap actual, int offsetX = 0, int offsetY = 0)
		{
			var expectedPixels = expected.Pixels;
			var actualPixels = actual.Pixels;
			double total = 0;
			for (int y = 0; y < actual.Height; y++)
			{
				for (int x = 0; x < actual.Width; x++)
				{
					var a = expectedPixels[(y + offsetY) * expected.Width + x + offsetX];
					var b = actualPixels[y * actual.Width + x];
					total += Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);
				}
			}
			return total / (3.0 * actual.Width * actual.Height);
		}

		public static byte[] EncodeImage(int width, int height, Func<int, int, SKColor> color, SKEncodedImageFormat format, SKColorType colorType = SKColorType.Rgba8888)
		{
			var pixels = new SKColor[width * height];
			using var bitmap = new SKBitmap(new SKImageInfo(width, height, colorType, colorType == SKColorType.Gray8 ? SKAlphaType.Opaque : SKAlphaType.Unpremul));
			for (int y = 0; y < height; y++)
			{
				for (int x = 0; x < width; x++)
				{
					pixels[y * width + x] = color(x, y);
				}
			}
			bitmap.Pixels = pixels;
			using var image = SKImage.FromBitmap(bitmap);
			using var data = image.Encode(format, 95);
			return data.ToArray();
		}
	}
}
