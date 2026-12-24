using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Infrastructure.Rendering;
using SmartPdfKit.Models;

namespace SmartPdfKit.Tests
{
	public class RenderingTests
	{
		private readonly PdfsharpProcessor _processor = new();
		private readonly PdfiumRenderer _renderer = new();

		[Theory]
		[InlineData(ImageFormat.Png)]
		[InlineData(ImageFormat.Jpeg)]
		public async Task Render_PageWithoutBackground_IsWhite(ImageFormat format)
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var page = await TestDocuments.RenderAsync(source, format);

			Assert.Equal(SKColors.White, page.GetPixel(page.Width - 5, page.Height - 5));
			var text = TestDocuments.FindBounds(page, color => color.Red < 100);
			Assert.InRange(text.Left, 45, 60);
		}

		[Fact]
		public async Task Render_ManyPages_KeepsOrder()
		{
			var document = new PdfDocument();
			for (int i = 1; i <= 30; i++)
			{
				var page = document.AddPage();
				page.Width = XUnit.FromPoint(100 + i);
				page.Height = XUnit.FromPoint(100);
			}
			using var source = document.ToStream();

			var images = (await _renderer.RenderToImagesAsync(source, new ImageConversionOptions { Dpi = 72 })).ToList();

			Assert.Equal(Enumerable.Range(101, 30), images.Select(image => SKBitmap.DecodeBounds(image).Width));
		}

		[Fact]
		public async Task Render_StreamNotAtStart_RendersWholeDocument()
		{
			string path = Path.GetTempFileName();
			try
			{
				File.WriteAllBytes(path, TestDocuments.CreatePages(2).ToStream().ToArray());
				using var file = File.OpenRead(path);
				file.Position = 100;
				Assert.Equal(2, (await _renderer.RenderToImagesAsync(file, new ImageConversionOptions { Dpi = 36 })).Count());
			}
			finally
			{
				File.Delete(path);
			}
		}

		[Fact]
		public async Task Render_ProtectedDocument_NeedsPassword()
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var locked = await _processor.ProtectAsync(source, new ProtectionOptions { UserPassword = "user", OwnerPassword = "owner" });

			await Assert.ThrowsAsync<PdfProcessingException>(() => _renderer.RenderToImagesAsync(locked, new ImageConversionOptions()));
			Assert.Single(await _renderer.RenderToImagesAsync(locked, new ImageConversionOptions { Dpi = 36, Password = "user" }));
		}

		[Fact]
		public async Task Render_InvalidData_ThrowsProcessingException()
		{
			using var source = new MemoryStream(new byte[] { 1, 2, 3 });
			await Assert.ThrowsAsync<PdfProcessingException>(() => _renderer.RenderToImagesAsync(source, new ImageConversionOptions()));
		}

		[Fact]
		public async Task Render_Cancelled_Throws()
		{
			using var source = TestDocuments.CreatePages(20).ToStream();
			using var cancellation = new CancellationTokenSource();
			var rendering = _renderer.RenderToImagesAsync(source, new ImageConversionOptions { Dpi = 150 }, cancellation.Token);
			cancellation.Cancel();
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rendering);
		}

		[Theory]
		[InlineData(0, false)]
		[InlineData(90, false)]
		[InlineData(180, false)]
		[InlineData(270, false)]
		[InlineData(-90, false)]
		[InlineData(0, true)]
		[InlineData(90, true)]
		public async Task Crop_CutsMarginsOfTheDisplayedPage(int rotation, bool shiftedOrigin)
		{
			var box = shiftedOrigin ? new PdfRectangle(new XPoint(40, 60), new XPoint(360, 560)) : null;
			using var source = TestDocuments.CreateColorGrid(rotation, box).ToStream();

			using var cropped = await _processor.CropAsync(source, new CropOptions { Left = 20, Top = 40, Right = 60, Bottom = 80 });

			using var before = await TestDocuments.RenderAsync(source);
			using var after = await TestDocuments.RenderAsync(cropped);
			Assert.Equal(before.Width - 80, after.Width);
			Assert.Equal(before.Height - 120, after.Height);
			Assert.InRange(TestDocuments.Difference(before, after, 20, 40), 0, 1);
		}

		[Fact]
		public async Task Crop_Twice_CutsFromTheVisibleArea()
		{
			using var source = TestDocuments.CreateColorGrid(90).ToStream();
			var options = new CropOptions { Left = 10, Top = 10, UsePercentage = true };
			using var once = await _processor.CropAsync(source, options);
			using var twice = await _processor.CropAsync(once, options);

			using var page = await TestDocuments.RenderAsync(twice);
			Assert.Equal(600 * 0.81, page.Width, 1.0);
			Assert.Equal(400 * 0.81, page.Height, 1.0);
		}

		[Theory]
		[InlineData(0)]
		[InlineData(90)]
		[InlineData(180)]
		[InlineData(270)]
		public async Task Watermark_IsUprightAndCentered(int rotation)
		{
			var document = new PdfDocument();
			var page = document.AddPage();
			page.MediaBox = new PdfRectangle(new XPoint(100, 50), new XPoint(600, 650));
			page.CropBox = new PdfRectangle(new XPoint(150, 50), new XPoint(600, 550));
			page.Rotate = rotation;
			using var source = document.ToStream();

			using var marked = await _processor.AddWatermarkAsync(source, new WatermarkOptions { Text = "HHHHHHHH", Rotation = 0, Opacity = 1, FontSize = 30 });

			using var image = await TestDocuments.RenderAsync(marked);
			var text = TestDocuments.FindBounds(image, color => color.Red < 200);
			Assert.True(text.Width > text.Height * 3, $"The watermark is not horizontal: {text}");
			Assert.Equal(image.Width / 2.0, text.MidX, 4.0);
			Assert.Equal(image.Height / 2.0, text.MidY, 8.0);
		}

		[Theory]
		[InlineData(0, 255, 255)]
		[InlineData(0.3, 210, 225)]
		[InlineData(1, 126, 130)]
		public async Task Watermark_HasTheRequestedOpacity(double opacity, int darkestFrom, int darkestTo)
		{
			var document = new PdfDocument();
			document.AddPage();
			using var source = document.ToStream();

			using var marked = await _processor.AddWatermarkAsync(source, new WatermarkOptions { Opacity = opacity });

			using var image = await TestDocuments.RenderAsync(marked);
			Assert.InRange(image.Pixels.Min(color => color.Red), darkestFrom, darkestTo);
		}

		[Fact]
		public async Task TextToPdf_LongWord_StaysInsideTheMargins()
		{
			using var pdf = await _processor.TextToPdfAsync("short " + new string('W', 300) + " end", new TextToPdfOptions { Margin = 50 });
			using var page = await TestDocuments.RenderAsync(pdf);

			var text = TestDocuments.FindBounds(page, color => color.Red < 128);
			Assert.InRange(text.Left, 48, 60);
			Assert.InRange(text.Right, page.Width - 70, page.Width - 48);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public async Task ImageToPdf_Margin_SurroundsTheImage(bool autoPageSize)
		{
			byte[] png = TestDocuments.EncodeImage(2000, 1000, (_, _) => SKColors.Black, SKEncodedImageFormat.Png);
			using var pdf = await _processor.ImageToPdfAsync(new[] { new MemoryStream(png) }, new ImageToPdfOptions { AutoPageSize = autoPageSize, Margin = 30 });
			using var page = await TestDocuments.RenderAsync(pdf);

			var image = TestDocuments.FindBounds(page, color => color.Red < 128);
			Assert.InRange(image.Left, 29, 31);
			Assert.InRange(page.Width - image.Right, 29, 32);
			if (!autoPageSize)
			{
				Assert.Equal(595, page.Width, 1.0);
				Assert.Equal(842, page.Height, 1.0);
			}
		}
	}
}
