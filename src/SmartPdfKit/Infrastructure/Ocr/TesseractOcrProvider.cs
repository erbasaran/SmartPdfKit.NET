using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;
using TesseractOCR;
using TesseractOCR.Enums;
using TesseractOCR.Renderers;

namespace SmartPdfKit.Infrastructure.Ocr
{
	/// <summary>
	/// Implements <see cref="IOcrProvider"/> using the Tesseract OCR engine.
	/// </summary>
	public class TesseractOcrProvider : IOcrProvider
	{
		private readonly IPdfRenderer _pdfRenderer;

		/// <summary>
		/// Initializes a new instance of the <see cref="TesseractOcrProvider"/> class.
		/// </summary>
		/// <param name="pdfRenderer">The PDF page renderer.</param>
		public TesseractOcrProvider(IPdfRenderer pdfRenderer)
		{
			_pdfRenderer = pdfRenderer ?? throw new ArgumentNullException(nameof(pdfRenderer));
		}

		/// <inheritdoc/>
		public async Task<OcrResult> PerformOcrAsync(Stream pdfStream, OcrOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			// Rendering is expensive, so find out first whether OCR can run at all.
			string tessDataPath = FindTessData(options);

			var imageConversionOptions = new ImageConversionOptions
			{
				Format = SmartPdfKit.Models.ImageFormat.Png,
				Dpi = options.Dpi,
				Password = options.Password
			};
			var pages = (await _pdfRenderer.RenderToImagesAsync(pdfStream, imageConversionOptions, cancellationToken).ConfigureAwait(false)).ToList();

			try
			{
				return await Task.Run(() =>
				{
					try
					{
						using var engine = CreateEngine(tessDataPath, options);
						return options.Mode == OcrMode.SearchablePdf
							? CreateSearchablePdf(engine, pages, tessDataPath, options, cancellationToken)
							: Recognize(engine, pages, options, null, cancellationToken);
					}
					catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is PdfOcrException))
					{
						throw new PdfOcrException("Tesseract failed to recognize the document.", ex);
					}
				}, cancellationToken).ConfigureAwait(false);
			}
			finally
			{
				foreach (var page in pages)
				{
					page?.Dispose();
				}
			}
		}

		private static string FindTessData(OcrOptions options)
		{
			string? path = options.TessDataPath;
			if (string.IsNullOrEmpty(path))
			{
				path = Environment.GetEnvironmentVariable("TESSDATA_PREFIX");
			}
			if (string.IsNullOrEmpty(path))
			{
				path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tessdata");
			}

			if (!Directory.Exists(path))
			{
				throw new PdfOcrException($"Tessdata directory not found at: '{path}'. Please download the relevant language files (.traineddata) from https://github.com/tesseract-ocr/tessdata_best and place them in that folder.");
			}

			foreach (var language in options.Language.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
			{
				// Tesseract uses a leading '~' to exclude a language.
				if (language[0] != '~' && !File.Exists(Path.Combine(path, language + ".traineddata")))
				{
					throw new PdfOcrException($"Language file '{language}.traineddata' not found in '{path}'. Please download it from https://github.com/tesseract-ocr/tessdata_best.");
				}
			}
			return path!;
		}

		private static Engine CreateEngine(string tessDataPath, OcrOptions options)
		{
			try
			{
				return new Engine(tessDataPath, options.Language, EngineMode.Default);
			}
			catch (Exception ex)
			{
				throw new PdfOcrException($"Failed to initialize Tesseract OCR engine with language '{options.Language}' using data path '{tessDataPath}'. Please verify Tesseract is installed and language data files exist.", ex);
			}
		}

		/// <summary>
		/// Recognizes all pages, adding each one to <paramref name="renderer"/> if there is one.
		/// </summary>
		private static OcrResult Recognize(Engine engine, List<Stream> pages, OcrOptions options, IResult? renderer, CancellationToken cancellationToken)
		{
			var text = new StringBuilder();
			float totalConfidence = 0;

			foreach (var pageStream in pages)
			{
				cancellationToken.ThrowIfCancellationRequested();
				using (pageStream)
				using (var image = TesseractOCR.Pix.Image.LoadFromMemory(StreamHelpers.StreamToBytes(pageStream)))
				{
					// The PNG does not carry its resolution. Without it Tesseract guesses, which hurts
					// accuracy and gives the pages of a searchable PDF the wrong size.
					image.XRes = options.Dpi;
					image.YRes = options.Dpi;

					using (var page = engine.Process(image))
					{
						text.AppendLine(page.Text);
						totalConfidence += page.MeanConfidence;
						if (renderer != null && !renderer.AddPage(page))
						{
							throw new PdfOcrException("Failed to add OCR page to the searchable PDF renderer.");
						}
					}
				}
			}

			return new OcrResult(text.ToString(), pages.Count > 0 ? totalConfidence / pages.Count : 0);
		}

		private static OcrResult CreateSearchablePdf(Engine engine, List<Stream> pages, string tessDataPath, OcrOptions options, CancellationToken cancellationToken)
		{
			// Tesseract can only write PDFs to disk.
			string tempFolder = Path.Combine(Path.GetTempPath(), "SmartPdfKit_temp_ocr_" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(tempFolder);
			try
			{
				string outputBase = Path.Combine(tempFolder, "ocr_result");
				OcrResult recognized;
				using (var renderer = Result.CreatePdfRenderer(outputBase, tessDataPath, false))
				using (renderer.BeginDocument("Searchable PDF"))
				{
					recognized = Recognize(engine, pages, options, renderer, cancellationToken);
				}

				cancellationToken.ThrowIfCancellationRequested();
				var searchablePdf = new MemoryStream(File.ReadAllBytes(outputBase + ".pdf"));
				return new OcrResult(recognized.Text, recognized.Confidence, searchablePdf);
			}
			finally
			{
				try
				{
					Directory.Delete(tempFolder, recursive: true);
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
					// A leftover temp folder must not hide the result or the original error.
				}
			}
		}
	}
}
