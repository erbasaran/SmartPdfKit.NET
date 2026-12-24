using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;
using PdfMetadata = SmartPdfKit.Models.PdfMetadata;

namespace SmartPdfKit.Infrastructure.Pdfsharp
{
	/// <summary>
	/// Implements <see cref="IPdfProcessor"/> using PDFsharp for core PDF editing operations.
	/// </summary>
	public class PdfsharpProcessor : IPdfProcessor
	{
		static PdfsharpProcessor()
		{
			RegisterFontResolver();
		}

		/// <inheritdoc/>
		public async Task<Stream> MergeAsync(IEnumerable<Stream> pdfStreams, CancellationToken cancellationToken = default)
		{
			if (pdfStreams == null) throw new ArgumentNullException(nameof(pdfStreams));

			return await RunAsync("Failed to merge PDF documents.", () =>
			{
				using var output = new PdfDocument();
				foreach (var pdfStream in pdfStreams)
				{
					StreamHelpers.UseSeekable(pdfStream, source =>
					{
						using var input = Open(source, null, PdfDocumentOpenMode.Import);
						AddPages(output, input, Enumerable.Range(1, input.PageCount), cancellationToken);
						return true;
					});
				}
				return Save(output);
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<IEnumerable<Stream>> SplitAsync(Stream pdfStream, SplitOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await RunAsync("Failed to split PDF document.", () => StreamHelpers.UseSeekable(pdfStream, source =>
			{
				using var input = Open(source, options.Password, PdfDocumentOpenMode.Import);
				var result = new List<Stream>();
				foreach (var pageNumbers in GetSplitGroups(options, input.PageCount))
				{
					result.Add(CopyPages(input, pageNumbers, cancellationToken));
				}
				return (IEnumerable<Stream>)result;
			}), cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> CompressAsync(Stream pdfStream, CompressOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await RunAsync("Failed to compress PDF document.", () => StreamHelpers.UseSeekable(pdfStream, source =>
			{
				Stream output;
				using (var document = Open(source, options.Password, PdfDocumentOpenMode.Modify))
				{
					PdfCompressor.Compress(document, options, cancellationToken);
					cancellationToken.ThrowIfCancellationRequested();
					output = Save(document);
				}

				// An already optimized file can grow when it is rewritten. Return it unchanged then, unless the caller
				// asked for more than a smaller file (removing metadata, or opening with a password, which decrypts).
				if (output.Length >= source.Length && !options.RemoveMetadata && string.IsNullOrEmpty(options.Password))
				{
					output = new MemoryStream(checked((int)source.Length));
					source.Position = 0;
					source.CopyTo(output);
					output.Position = 0;
				}
				return output;
			}), cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> RotateAsync(Stream pdfStream, int rotationDegrees, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));

			return await EditAsync(pdfStream, null, "Failed to rotate PDF document.", document =>
			{
				foreach (var page in document.Pages)
				{
					cancellationToken.ThrowIfCancellationRequested();
					page.Rotate = NormalizeAngle(page.Rotate % 360 + rotationDegrees % 360);
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> CropAsync(Stream pdfStream, CropOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await EditAsync(pdfStream, options.Password, "Failed to crop PDF document.", document =>
			{
				int pageNumber = 0;
				foreach (var page in document.Pages)
				{
					cancellationToken.ThrowIfCancellationRequested();
					pageNumber++;
					page.CropBox = GetCroppedBox(GetVisibleBox(page), NormalizeAngle(page.Rotate), options)
						?? throw new PdfProcessingException($"Invalid crop bounds on page {pageNumber}. Crop margins are too large.");
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> RemovePagesAsync(Stream pdfStream, IEnumerable<int> pageNumbers, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			return await EditAsync(pdfStream, null, "Failed to remove pages from PDF document.", document =>
			{
				// Distinct, so that naming a page twice does not also remove the page that takes its place.
				var pages = new SortedSet<int>(pageNumbers);
				foreach (var pageNumber in pages)
				{
					EnsurePageExists(pageNumber, document.PageCount);
				}
				if (pages.Count >= document.PageCount)
				{
					throw new PdfProcessingException("Cannot remove all pages from a PDF. At least 1 page must remain.");
				}

				foreach (var pageNumber in pages.Reverse())
				{
					cancellationToken.ThrowIfCancellationRequested();
					document.Pages.RemoveAt(pageNumber - 1);
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> TextToPdfAsync(string text, TextToPdfOptions options, CancellationToken cancellationToken = default)
		{
			if (text == null) throw new ArgumentNullException(nameof(text));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await RunAsync("Failed to convert text to PDF.", () =>
			{
				RegisterFontResolver();
				using var document = new PdfDocument();
				using (var writer = new PdfTextWriter(document, options))
				{
					writer.Write(text, cancellationToken);
				}
				return Save(document);
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> ImageToPdfAsync(IEnumerable<Stream> imageStreams, ImageToPdfOptions options, CancellationToken cancellationToken = default)
		{
			if (imageStreams == null) throw new ArgumentNullException(nameof(imageStreams));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await RunAsync("Failed to convert images to PDF.", () =>
			{
				using var document = new PdfDocument();
				foreach (var imageStream in imageStreams)
				{
					cancellationToken.ThrowIfCancellationRequested();
					StreamHelpers.UseSeekable(imageStream, source =>
					{
						using var image = XImage.FromStream(source);
						AddImagePage(document, image, options);
						return true;
					});
				}
				return Save(document);
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<PdfMetadata> GetMetadataAsync(Stream pdfStream, string? password = null, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));

			return await RunAsync("Failed to read PDF metadata.", () => StreamHelpers.UseSeekable(pdfStream, source =>
			{
				using var document = Open(source, password, PdfDocumentOpenMode.Import);
				var info = document.Info;
				return new PdfMetadata
				{
					Title = info.Title,
					Author = info.Author,
					Subject = info.Subject,
					Keywords = info.Keywords,
					Creator = info.Creator,
					Producer = info.Producer,
					CreationDate = info.CreationDate != DateTime.MinValue ? info.CreationDate : (DateTime?)null,
					ModificationDate = info.ModificationDate != DateTime.MinValue ? info.ModificationDate : (DateTime?)null
				};
			}), cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> SetMetadataAsync(Stream pdfStream, PdfMetadata metadata, string? password = null, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (metadata == null) throw new ArgumentNullException(nameof(metadata));

			return await EditAsync(pdfStream, password, "Failed to set PDF metadata.", document =>
			{
				var info = document.Info;
				info.Title = metadata.Title ?? string.Empty;
				info.Author = metadata.Author ?? string.Empty;
				info.Subject = metadata.Subject ?? string.Empty;
				info.Keywords = metadata.Keywords ?? string.Empty;
				info.Creator = metadata.Creator ?? string.Empty;

				if (metadata.CreationDate.HasValue)
				{
					info.CreationDate = metadata.CreationDate.Value;
				}
				if (metadata.ModificationDate.HasValue)
				{
					info.ModificationDate = metadata.ModificationDate.Value;
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> ProtectAsync(Stream pdfStream, ProtectionOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await EditAsync(pdfStream, null, "Failed to protect PDF document.", document =>
			{
				if (options.Encryption == PdfEncryption.Aes256)
				{
					document.SecurityHandler.SetEncryptionToV5();
				}
				else
				{
					document.SecurityHandler.SetEncryptionToV4UsingAES();
				}

				var settings = document.SecuritySettings;
				settings.UserPassword = options.UserPassword ?? string.Empty;
				settings.OwnerPassword = options.OwnerPassword ?? string.Empty;

				settings.PermitPrint = options.PermitPrint;
				settings.PermitFullQualityPrint = options.PermitPrint;
				settings.PermitModifyDocument = options.PermitModify;
				// Inserting, deleting and rotating pages is a separate permission in PDF, but still a modification.
				settings.PermitAssembleDocument = options.PermitModify;
				settings.PermitExtractContent = options.PermitCopy;
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> UnprotectAsync(Stream pdfStream, string password, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (password == null) throw new ArgumentNullException(nameof(password));

			return await EditAsync(pdfStream, password, "Failed to decrypt/unprotect PDF document.",
				document => document.SecurityHandler.SetEncryptionToNoneAndResetPasswords(),
				cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> AddWatermarkAsync(Stream pdfStream, WatermarkOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await EditAsync(pdfStream, options.Password, "Failed to add watermark to PDF.", document =>
			{
				int alpha = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, options.Opacity)) * 255);
				if (alpha == 0)
				{
					return; // PDFsharp ignores an alpha of 0 and would draw opaque text.
				}

				RegisterFontResolver();

				// Transparency requires PDF 1.4.
				if (document.Version < 14)
				{
					document.Version = 14;
				}

				var font = new XFont(options.FontName, options.FontSize, XFontStyleEx.Bold);
				var brush = new XSolidBrush(XColor.FromArgb(alpha, 128, 128, 128));
				var format = new XStringFormat
				{
					Alignment = XStringAlignment.Center,
					LineAlignment = XLineAlignment.Center
				};

				foreach (var page in document.Pages)
				{
					cancellationToken.ThrowIfCancellationRequested();
					var box = GetVisibleBox(page);
					using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

					// XGraphics measures y down from the media box height, ignoring the box origin and the page rotation.
					gfx.TranslateTransform((box.X1 + box.X2) / 2.0, page.Height.Point - (box.Y1 + box.Y2) / 2.0);
					gfx.RotateTransform(-options.Rotation - NormalizeAngle(page.Rotate));
					gfx.DrawString(options.Text, font, brush, new XPoint(0, 0), format);
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public async Task<Stream> ExtractPagesAsync(Stream pdfStream, IEnumerable<int> pageNumbers, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			return await RunAsync("Failed to extract pages from PDF document.", () => StreamHelpers.UseSeekable(pdfStream, source =>
			{
				using var input = Open(source, null, PdfDocumentOpenMode.Import);
				var pages = pageNumbers.ToList();
				if (pages.Count == 0)
				{
					throw new PdfProcessingException("Cannot extract 0 pages. At least 1 page must be extracted.");
				}
				return CopyPages(input, pages, cancellationToken);
			}), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Runs a CPU-bound operation on the thread pool and reports failures as <see cref="PdfProcessingException"/>.
		/// </summary>
		private static Task<T> RunAsync<T>(string errorMessage, Func<T> operation, CancellationToken cancellationToken)
		{
			return Task.Run(() =>
			{
				try
				{
					return operation();
				}
				catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is PdfProcessingException))
				{
					throw new PdfProcessingException(errorMessage, ex);
				}
			}, cancellationToken);
		}

		/// <summary>
		/// Opens a document for modification, applies an edit and returns the saved result.
		/// </summary>
		private static Task<Stream> EditAsync(Stream pdfStream, string? password, string errorMessage, Action<PdfDocument> edit, CancellationToken cancellationToken)
		{
			return RunAsync(errorMessage, () => StreamHelpers.UseSeekable(pdfStream, source =>
			{
				using var document = Open(source, password, PdfDocumentOpenMode.Modify);
				cancellationToken.ThrowIfCancellationRequested();
				edit(document);
				cancellationToken.ThrowIfCancellationRequested();
				return Save(document);
			}), cancellationToken);
		}

		private static PdfDocument Open(Stream source, string? password, PdfDocumentOpenMode mode)
		{
			return string.IsNullOrEmpty(password)
				? PdfReader.Open(source, mode)
				: PdfReader.Open(source, password, mode);
		}

		private static Stream Save(PdfDocument document)
		{
			var output = new MemoryStream();
			document.Save(output);
			output.Position = 0;
			return output;
		}

		private static Stream CopyPages(PdfDocument input, IEnumerable<int> pageNumbers, CancellationToken cancellationToken)
		{
			using var output = new PdfDocument();
			AddPages(output, input, pageNumbers, cancellationToken);
			return Save(output);
		}

		private static void AddPages(PdfDocument output, PdfDocument input, IEnumerable<int> pageNumbers, CancellationToken cancellationToken)
		{
			foreach (var pageNumber in pageNumbers)
			{
				cancellationToken.ThrowIfCancellationRequested();
				EnsurePageExists(pageNumber, input.PageCount);
				output.AddPage(input.Pages[pageNumber - 1]);
			}
		}

		private static void EnsurePageExists(int pageNumber, int pageCount)
		{
			if (pageNumber < 1 || pageNumber > pageCount)
			{
				throw new PdfProcessingException($"Page number {pageNumber} is out of bounds. The PDF has only {pageCount} pages.");
			}
		}

		private static void RegisterFontResolver()
		{
			if (GlobalFontSettings.FontResolver == null)
			{
				try
				{
					GlobalFontSettings.FontResolver = new FallbackFontResolver();
				}
				catch (InvalidOperationException)
				{
					// Catch race conditions where another thread set it first.
				}
			}
		}

		private static IEnumerable<IEnumerable<int>> GetSplitGroups(SplitOptions options, int pageCount)
		{
			switch (options.Mode)
			{
				case SplitMode.SplitAll:
					return Enumerable.Range(1, pageCount).Select(page => Enumerable.Repeat(page, 1));

				case SplitMode.SplitFixedSize:
					int size = options.PageInterval;
					if (size <= 0)
					{
						throw new PdfProcessingException("Page interval must be greater than zero for fixed-size splitting.");
					}
					int groupCount = (pageCount - 1) / size + 1;
					return Enumerable.Range(0, groupCount).Select(i => Enumerable.Range(i * size + 1, Math.Min(size, pageCount - i * size)));

				case SplitMode.SplitByRanges:
					return ParseRanges(options.Ranges, pageCount);

				default:
					throw new PdfProcessingException($"Unknown split mode '{options.Mode}'.");
			}
		}

		private static List<IEnumerable<int>> ParseRanges(string? ranges, int pageCount)
		{
			var result = new List<IEnumerable<int>>();
			foreach (var part in (ranges ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
			{
				if (string.IsNullOrWhiteSpace(part))
				{
					continue;
				}

				var bounds = part.Split('-');
				int end = 0;
				if (bounds.Length > 2 || !int.TryParse(bounds[0], out int start) || (bounds.Length == 2 && !int.TryParse(bounds[1], out end)))
				{
					throw new PdfProcessingException($"Invalid page range '{part.Trim()}'. Expected a format like \"1-3, 5, 8-10\".");
				}

				if (bounds.Length == 1)
				{
					end = start;
				}
				if (start < 1 || end < 1 || Math.Min(start, end) > pageCount)
				{
					throw new PdfProcessingException($"Page range '{part.Trim()}' is out of bounds. The PDF has only {pageCount} pages.");
				}

				// A range may reach past the last page ("5-999" means "from page 5 on"), and may run backwards.
				start = Math.Min(start, pageCount);
				end = Math.Min(end, pageCount);
				var pages = Enumerable.Range(Math.Min(start, end), Math.Abs(end - start) + 1);
				result.Add(start <= end ? pages : pages.Reverse());
			}

			if (result.Count == 0)
			{
				throw new PdfProcessingException("Ranges must be specified for range-based splitting.");
			}
			return result;
		}

		private static void AddImagePage(PdfDocument document, XImage image, ImageToPdfOptions options)
		{
			var page = document.AddPage();
			double margin = options.Margin;
			double width = image.PointWidth;
			double height = image.PointHeight;
			double x = margin;
			double y = margin;

			if (options.AutoPageSize)
			{
				page.Width = XUnit.FromPoint(width + 2 * margin);
				page.Height = XUnit.FromPoint(height + 2 * margin);
			}
			else
			{
				page.Size = PageSize.A4;
				double printableWidth = page.Width.Point - 2 * margin;
				double printableHeight = page.Height.Point - 2 * margin;
				if (printableWidth <= 0 || printableHeight <= 0)
				{
					throw new PdfProcessingException("The page margin leaves no room for the image.");
				}

				double scale = Math.Min(1.0, Math.Min(printableWidth / width, printableHeight / height)); // Don't upscale
				width *= scale;
				height *= scale;
				x += (printableWidth - width) / 2.0;
				y += (printableHeight - height) / 2.0;
			}

			using var gfx = XGraphics.FromPdfPage(page);
			gfx.DrawImage(image, x, y, width, height);
		}

		private static int NormalizeAngle(int degrees) => (degrees % 360 + 360) % 360;

		/// <summary>
		/// Gets the part of the page that viewers show: the crop box clipped to the media box.
		/// </summary>
		private static PageBox GetVisibleBox(PdfPage page)
		{
			var media = new PageBox(page.MediaBoxReadOnly);
			if (!page.HasCropBox)
			{
				return media;
			}

			var crop = new PageBox(page.CropBoxReadOnly);
			var visible = new PageBox(
				Math.Max(media.X1, crop.X1),
				Math.Max(media.Y1, crop.Y1),
				Math.Min(media.X2, crop.X2),
				Math.Min(media.Y2, crop.Y2));
			return visible.X2 > visible.X1 && visible.Y2 > visible.Y1 ? visible : media;
		}

		/// <summary>
		/// Shrinks a box by the crop margins, which refer to the page as it is displayed.
		/// Returns null if nothing would remain.
		/// </summary>
		private static PdfRectangle? GetCroppedBox(PageBox box, int rotation, CropOptions options)
		{
			double left = options.Left;
			double top = options.Top;
			double right = options.Right;
			double bottom = options.Bottom;

			if (options.UsePercentage)
			{
				bool sideways = rotation == 90 || rotation == 270;
				double width = (sideways ? box.Y2 - box.Y1 : box.X2 - box.X1) / 100.0;
				double height = (sideways ? box.X2 - box.X1 : box.Y2 - box.Y1) / 100.0;
				left *= width;
				right *= width;
				top *= height;
				bottom *= height;
			}

			// Boxes are stored unrotated, so map each displayed edge back to the edge it came from.
			switch (rotation)
			{
				case 90:
					(left, top, right, bottom) = (top, right, bottom, left);
					break;
				case 180:
					(left, top, right, bottom) = (right, bottom, left, top);
					break;
				case 270:
					(left, top, right, bottom) = (bottom, left, top, right);
					break;
			}

			double x1 = box.X1 + left;
			double y1 = box.Y1 + bottom;
			double x2 = box.X2 - right;
			double y2 = box.Y2 - top;
			return x2 > x1 && y2 > y1 ? new PdfRectangle(new XPoint(x1, y1), new XPoint(x2, y2)) : null;
		}

		/// <summary>
		/// A page box in PDF user space with ordered corners.
		/// </summary>
		private readonly struct PageBox
		{
			public PageBox(double x1, double y1, double x2, double y2)
			{
				X1 = x1;
				Y1 = y1;
				X2 = x2;
				Y2 = y2;
			}

			public PageBox(PdfRectangle rectangle)
				: this(
					Math.Min(rectangle.X1, rectangle.X2),
					Math.Min(rectangle.Y1, rectangle.Y2),
					Math.Max(rectangle.X1, rectangle.X2),
					Math.Max(rectangle.Y1, rectangle.Y2))
			{
			}

			public double X1 { get; }

			public double Y1 { get; }

			public double X2 { get; }

			public double Y2 { get; }
		}
	}
}
