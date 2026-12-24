using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace SmartPdfKit.Infrastructure.Text
{
	/// <summary>
	/// Implements <see cref="IPdfTextExtractor"/> using UglyToad.PdfPig.
	/// </summary>
	public class PdfPigTextExtractor : IPdfTextExtractor
	{
		/// <inheritdoc/>
		public async Task<string> ExtractTextAsync(Stream pdfStream, TextExtractionOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await Task.Run(() =>
			{
				try
				{
					return StreamHelpers.UseSeekable(pdfStream, source => Extract(source, options, cancellationToken));
				}
				catch (Exception ex) when (!(ex is OperationCanceledException))
				{
					throw new PdfParsingException("Failed to extract text from PDF document.", ex);
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		private static string Extract(Stream source, TextExtractionOptions options, CancellationToken cancellationToken)
		{
			// A font missing from the file should cost its text at most, not the whole document.
			var parsingOptions = new ParsingOptions { SkipMissingFonts = true };
			if (options.Password is { Length: > 0 } password)
			{
				parsingOptions.Password = password;
			}

			var text = new StringBuilder();
			using (var document = PdfDocument.Open(source, parsingOptions))
			{
				foreach (var page in document.GetPages())
				{
					cancellationToken.ThrowIfCancellationRequested();
					// Page.Text would run lines and words together, because PDF does not store the breaks between them.
					text.AppendLine(ContentOrderTextExtractor.GetText(page));
				}
			}
			return text.ToString();
		}
	}
}
