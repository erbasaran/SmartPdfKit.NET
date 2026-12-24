using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Pdfsharp;
using SmartPdfKit.Models;

namespace SmartPdfKit.Tests
{
	public class DocumentEditingTests
	{
		private readonly PdfsharpProcessor _processor = new();

		[Fact]
		public async Task RemovePages_DuplicateNumbers_RemovesEachPageOnce()
		{
			using var source = TestDocuments.CreatePages(4).ToStream();
			using var result = await _processor.RemovePagesAsync(source, new[] { 2, 2 });
			Assert.Equal(new[] { "Page1", "Page3", "Page4" }, await TestDocuments.ReadPageTextsAsync(result));
		}

		[Fact]
		public async Task RemovePages_AllPages_Throws()
		{
			using var source = TestDocuments.CreatePages(2).ToStream();
			await Assert.ThrowsAsync<PdfProcessingException>(() => _processor.RemovePagesAsync(source, new[] { 1, 2 }));
		}

		[Theory]
		[InlineData("1-2, 4", "Page1 Page2|Page4")]
		[InlineData("3-1", "Page3 Page2 Page1")]
		[InlineData("4-999", "Page4 Page5")]
		[InlineData("5", "Page5")]
		public async Task Split_Ranges_ContainTheRequestedPages(string ranges, string expected)
		{
			using var source = TestDocuments.CreatePages(5).ToStream();
			var parts = await _processor.SplitAsync(source, new SplitOptions { Mode = SplitMode.SplitByRanges, Ranges = ranges });

			var texts = new List<string>();
			foreach (var part in parts)
			{
				texts.Add(string.Join(" ", await TestDocuments.ReadPageTextsAsync(part)));
			}
			Assert.Equal(expected, string.Join("|", texts));
		}

		[Theory]
		[InlineData("7-10")]
		[InlineData("6")]
		[InlineData("0-2")]
		[InlineData("abc")]
		[InlineData("1-2-3")]
		[InlineData("-3")]
		[InlineData(",")]
		public async Task Split_InvalidRanges_Throws(string ranges)
		{
			using var source = TestDocuments.CreatePages(5).ToStream();
			await Assert.ThrowsAsync<PdfProcessingException>(() => _processor.SplitAsync(source, new SplitOptions { Mode = SplitMode.SplitByRanges, Ranges = ranges }));
		}

		[Theory]
		[InlineData(-90, 270)]
		[InlineData(450, 90)]
		[InlineData(-360, 0)]
		public async Task Rotate_IsStoredAsStandardAngle(int degrees, int expected)
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var rotated = await _processor.RotateAsync(source, degrees);
			using var result = TestDocuments.Reopen(rotated);
			Assert.Equal(expected, result.Pages[0].Rotate);
		}

		[Fact]
		public async Task TextToPdf_FormFeed_StartsNewPageAndKeepsText()
		{
			using var pdf = await _processor.TextToPdfAsync("First\fSecond\nline\n\f\nThird", new TextToPdfOptions());
			Assert.Equal(new[] { "First", "Second", "line", "Third" }, await TestDocuments.ReadPageTextsAsync(pdf));
			using var result = TestDocuments.Reopen(pdf);
			Assert.Equal(3, result.PageCount);
		}

		[Fact]
		public async Task TextToPdf_Wrapping_KeepsAllWords()
		{
			var words = Enumerable.Range(1, 2000).Select(i => "word" + i).ToArray();
			using var pdf = await _processor.TextToPdfAsync(string.Join(" ", words), new TextToPdfOptions());
			var lines = await TestDocuments.ReadPageTextsAsync(pdf);
			Assert.Equal(words, lines.SelectMany(line => line.Split(' ')));
		}

		[Fact]
		public async Task TextToPdf_MarginTooLarge_Throws()
		{
			await Assert.ThrowsAsync<PdfProcessingException>(() => _processor.TextToPdfAsync("text", new TextToPdfOptions { Margin = 500 }));
		}

		[Theory]
		[InlineData("Times New Roman", "Times")]
		[InlineData("Courier New", "Courier")]
		[InlineData("Helvetica", "Arial")]
		[InlineData("No Such Font", "Arial")]
		public async Task TextToPdf_UsesTheRequestedFont(string fontName, string expected)
		{
			Assert.SkipUnless(OperatingSystem.IsWindows(), "Expects the fonts that ship with Windows.");

			using var pdf = await _processor.TextToPdfAsync("text", new TextToPdfOptions { FontName = fontName });
			using var result = TestDocuments.Reopen(pdf);
			var fonts = result.Internals.GetAllObjects().OfType<PdfDictionary>().Select(d => (d.Elements["/BaseFont"] as PdfName)?.Value).OfType<string>();
			Assert.All(fonts, font => Assert.Contains(expected, font));
		}

		[Theory]
		[InlineData(PdfEncryption.Aes128, 4)]
		[InlineData(PdfEncryption.Aes256, 5)]
		public async Task Protect_UsesTheRequestedEncryption(PdfEncryption encryption, int expectedVersion)
		{
			using var source = TestDocuments.CreatePages(1).ToStream();
			using var locked = (MemoryStream)await _processor.ProtectAsync(source, new ProtectionOptions
			{
				UserPassword = "user",
				OwnerPassword = "owner",
				Encryption = encryption,
				PermitModify = false
			});

			Assert.Contains($"/V {expectedVersion}", System.Text.Encoding.Latin1.GetString(locked.ToArray()));
			await Assert.ThrowsAsync<PdfProcessingException>(() => _processor.GetMetadataAsync(locked));
			await Assert.ThrowsAsync<PdfProcessingException>(() => _processor.UnprotectAsync(locked, "user"));

			using var unlocked = await _processor.UnprotectAsync(locked, "owner");
			Assert.Equal(new[] { "Page1" }, await TestDocuments.ReadPageTextsAsync(unlocked));
		}

		[Fact]
		public async Task Watermark_ContentStreamWithFilterArray_IsPreserved()
		{
			var document = TestDocuments.CreatePages(1);
			using var intermediate = document.ToStream();
			using var reopened = TestDocuments.Reopen(intermediate);
			foreach (var stream in reopened.Internals.GetAllObjects().OfType<PdfDictionary>().Where(d => d.Elements["/Filter"] is PdfName))
			{
				stream.Elements["/Filter"] = new PdfArray(reopened, new PdfName("/FlateDecode"));
			}
			using var source = reopened.ToStream();

			using var marked = await _processor.AddWatermarkAsync(source, new WatermarkOptions { Rotation = 0 });
			Assert.Contains("Page1", await TestDocuments.ReadPageTextsAsync(marked));
			using var compressed = await _processor.CompressAsync(source, new CompressOptions());
			Assert.Equal(new[] { "Page1" }, await TestDocuments.ReadPageTextsAsync(compressed));
		}
	}
}
