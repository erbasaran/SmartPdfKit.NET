using Microsoft.Extensions.DependencyInjection;
using SmartPdfKit.Builder;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Extensions;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;
using SmartPdfKit.Services;

namespace SmartPdfKit.Tests
{
	/// <summary>
	/// Runs the service, its extensions and the fluent editor against the real engines and the file system.
	/// </summary>
	public sealed class IntegrationTests : IDisposable
	{
		private readonly PdfService _service = TestDocuments.CreateService();
		private readonly string _directory = Directory.CreateTempSubdirectory("SmartPdfKit_tests_").FullName;

		public void Dispose() => Directory.Delete(_directory, recursive: true);

		private string CreateFile(int pages, string name = "source.pdf")
		{
			string path = Path.Combine(_directory, name);
			File.WriteAllBytes(path, TestDocuments.CreatePages(pages).ToStream().ToArray());
			return path;
		}

		[Fact]
		public async Task AddSmartPdfKit_WithoutLogging_ProvidesWorkingService()
		{
			using var provider = new ServiceCollection().AddSmartPdfKit().BuildServiceProvider();
			var service = provider.GetRequiredService<IPdfService>();
			using var pdf = await service.ConvertTextToPdfAsync("text");
			Assert.True(pdf.Length > 0);
		}

		[Fact]
		public void AddSmartPdfKit_KeepsCustomRegistrations()
		{
			var ocr = new MockOcrProvider();
			using var provider = new ServiceCollection().AddSingleton<IOcrProvider>(ocr).AddSmartPdfKit().BuildServiceProvider();
			Assert.Same(ocr, provider.GetRequiredService<IOcrProvider>());
		}

		[Fact]
		public async Task ConvertToText_KeepsLinesApart()
		{
			using var pdf = await _service.ConvertTextToPdfAsync("Hello World\nSecond line");
			string text = await _service.ConvertToTextAsync(pdf);
			Assert.Equal(new[] { "Hello World", "Second line" }, text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
		}

		[Fact]
		public async Task FileOverload_CanOverwriteItsSource()
		{
			string path = CreateFile(3);
			await _service.RemovePagesAsync(path, path, new[] { 1 });
			Assert.Equal(new[] { "Page2", "Page3" }, await TestDocuments.ReadPageTextsAsync(new MemoryStream(File.ReadAllBytes(path))));
		}

		[Fact]
		public async Task MergeFiles_CanOverwriteAnInput()
		{
			string first = CreateFile(1, "first.pdf");
			string second = CreateFile(2, "second.pdf");
			await _service.MergeAsync(new[] { first, second }, first);
			Assert.Equal(new[] { "Page1", "Page1", "Page2" }, await TestDocuments.ReadPageTextsAsync(new MemoryStream(File.ReadAllBytes(first))));
		}

		[Theory]
		[InlineData("part.pdf", "part_1.pdf", "part_2.pdf")]
		[InlineData("part", "part_1.pdf", "part_2.pdf")]
		[InlineData("part-{0:D3}.pdf", "part-001.pdf", "part-002.pdf")]
		public async Task SplitFiles_NeverOverwriteEachOther(string pattern, params string[] expected)
		{
			string output = Path.Combine(_directory, "parts");
			await _service.SplitAsync(CreateFile(2), output, pattern);
			Assert.Equal(expected, Directory.GetFiles(output).Select(Path.GetFileName).Order());
		}

		[Fact]
		public async Task ConvertToImageFiles_JpegGetsJpegExtension()
		{
			string output = Path.Combine(_directory, "images");
			await _service.ConvertToImagesAsync(CreateFile(1), output, options: new ImageConversionOptions { Format = ImageFormat.Jpeg, Dpi = 36 });
			Assert.Equal("page_1.jpg", Path.GetFileName(Directory.GetFiles(output).Single()));
		}

		[Fact]
		public async Task Editor_ReleasesTheFileAndKeepsTheResult()
		{
			string path = CreateFile(2);
			Stream result;
			using (var editor = SmartPdfEditor.Open(path, _service))
			{
				result = await editor.ExtractPages(new[] { 2 }).SaveAsync();
				File.Delete(path); // Fails if the editor still holds the file.
			}
			Assert.Equal(new[] { "Page2" }, await TestDocuments.ReadPageTextsAsync(result));
		}

		[Fact]
		public async Task Editor_ContinuesFromTheSavedResult()
		{
			using var source = TestDocuments.CreatePages(4).ToStream();
			using var editor = SmartPdfEditor.Open(source, _service);

			(await editor.RemovePages(new[] { 1 }).SaveAsync()).Dispose();
			await editor.RemovePages(new[] { 1 }).SaveAsync(Path.Combine(_directory, "result.pdf"));
			using var result = await editor.SaveAsync();

			Assert.Equal(new[] { "Page3", "Page4" }, await TestDocuments.ReadPageTextsAsync(result));
			Assert.True(source.CanRead);
		}

		[Fact]
		public async Task Editor_WithoutOperations_DoesNotDisposeTheSource()
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using (var editor = SmartPdfEditor.Open(source, _service))
			{
				await editor.SaveAsync(Path.Combine(_directory, "copy.pdf"));
			}
			Assert.True(source.CanRead);
			Assert.Equal(source.ToArray(), File.ReadAllBytes(Path.Combine(_directory, "copy.pdf")));
		}

		[Fact]
		public async Task Editor_CanOverwriteTheOpenedFile()
		{
			string path = CreateFile(3);
			using (var editor = SmartPdfEditor.Open(path, _service))
			{
				await editor.RemovePages(new[] { 2 }).SetMetadata(new PdfMetadata { Title = "New" }).SaveAsync(path);
			}
			Assert.Equal("New", (await _service.GetMetadataAsync(path)).Title);
		}

		[Fact]
		public async Task Editor_UnprotectsAndProtects()
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var locked = await _service.ProtectAsync(source, new ProtectionOptions { OwnerPassword = "old", UserPassword = "old" });
			using var editor = SmartPdfEditor.Open(locked, _service);
			using var result = await editor.Unprotect("old").Rotate(90).Protect(new ProtectionOptions { OwnerPassword = "new", UserPassword = "new" }).SaveAsync();
			Assert.NotNull(await _service.GetMetadataAsync(result, "new"));
		}

		[Fact]
		public async Task Service_CanBeUsedConcurrently()
		{
			byte[] source = TestDocuments.CreatePages(5).ToStream().ToArray();

			var runs = Enumerable.Range(0, 24).Select(i => Task.Run(async () =>
			{
				using var marked = await _service.AddWatermarkAsync(new MemoryStream(source), new WatermarkOptions { Text = "Copy" + i, Rotation = 0 });
				using var compressed = await _service.CompressAsync(marked);
				var images = (await _service.ConvertToImagesAsync(compressed, new ImageConversionOptions { Dpi = 50 })).ToList();
				string text = await _service.ConvertToTextAsync(compressed);
				return (images.Count, Text: text);
			}, TestContext.Current.CancellationToken)).ToList();

			var results = await Task.WhenAll(runs);
			Assert.All(results, result => Assert.Equal(5, result.Count));
			for (int i = 0; i < results.Length; i++)
			{
				Assert.Equal(5, results[i].Text.Split('\n').Count(line => line.Contains("Copy" + i)));
			}
		}

		[Fact]
		public async Task Service_RejectsInvalidOptions()
		{
			using var pdf = TestDocuments.CreatePages(1).ToStream();
			await Assert.ThrowsAsync<ArgumentException>(() => _service.CropAsync(pdf, new CropOptions { Left = double.NaN }));
			await Assert.ThrowsAsync<ArgumentException>(() => _service.ProtectAsync(pdf, new ProtectionOptions()));
			await Assert.ThrowsAsync<ArgumentException>(() => _service.AddWatermarkAsync(pdf, new WatermarkOptions { FontSize = 0 }));
			await Assert.ThrowsAsync<ArgumentException>(() => _service.CompressAsync(pdf, new CompressOptions { ImageQuality = 101 }));
			await Assert.ThrowsAsync<ArgumentException>(() => _service.ConvertTextToPdfAsync("text", new TextToPdfOptions { Margin = -1 }));
			await Assert.ThrowsAsync<ArgumentException>(() => _service.OcrAsync(pdf, new OcrOptions { Dpi = 0 }));
		}

		[Fact]
		public async Task Ocr_MissingLanguage_FailsWithClearMessage()
		{
			using var pdf = TestDocuments.CreatePages(1).ToStream();
			var exception = await Assert.ThrowsAsync<PdfOcrException>(() => _service.OcrAsync(pdf, new OcrOptions { TessDataPath = _directory, Language = "xyz" }));
			Assert.Contains("xyz.traineddata", exception.Message);
		}

		[Theory]
		[InlineData(OcrMode.TextOnly)]
		[InlineData(OcrMode.SearchablePdf)]
		public async Task Ocr_ReadsRenderedText(OcrMode mode)
		{
			string? tessData = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
			Assert.SkipUnless(tessData != null && File.Exists(Path.Combine(tessData, "eng.traineddata")), "Set TESSDATA_PREFIX to a folder with eng.traineddata to run OCR tests.");

			using var pdf = await _service.ConvertTextToPdfAsync("The quick brown fox jumps", new TextToPdfOptions { FontSize = 20 });
			using var page = TestDocuments.Reopen(pdf);
			using var result = await _service.OcrAsync(pdf, new OcrOptions { Mode = mode });

			Assert.Contains("quick brown fox", result.Text);
			Assert.InRange(result.Confidence, 0.5f, 1f);
			if (mode == OcrMode.SearchablePdf)
			{
				using var searchable = TestDocuments.Reopen(result.SearchablePdfStream!);
				Assert.Equal(page.Pages[0].Width.Point, searchable.Pages[0].Width.Point, 1.0);
				Assert.Equal(page.Pages[0].Height.Point, searchable.Pages[0].Height.Point, 1.0);
				Assert.Contains("quick", await _service.ConvertToTextAsync(result.SearchablePdfStream!));
			}
		}
	}
}
