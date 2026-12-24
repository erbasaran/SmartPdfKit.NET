using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PDFtoImage;
using SkiaSharp;
using SmartPdfKit.Exceptions;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;

namespace SmartPdfKit.Infrastructure.Rendering
{
	/// <summary>
	/// Implements <see cref="IPdfRenderer"/> using PDFium and SkiaSharp to render PDF pages to images.
	/// Pages are rendered on an opaque white background, including annotations and form field values.
	/// </summary>
	public class PdfiumRenderer : IPdfRenderer
	{
		// PDFium runs one call at a time in the whole process. Taking turns page by page keeps concurrent documents from
		// fighting over its lock on every call, does not block threads, and lets small documents pass large ones.
		private static readonly SemaphoreSlim _pdfium = new SemaphoreSlim(1, 1);

		/// <inheritdoc/>
		public async Task<IEnumerable<Stream>> RenderToImagesAsync(Stream pdfStream, ImageConversionOptions options, CancellationToken cancellationToken = default)
		{
			if (pdfStream == null) throw new ArgumentNullException(nameof(pdfStream));
			if (options == null) throw new ArgumentNullException(nameof(options));

			return await Task.Run(async () =>
			{
				try
				{
					return await RenderAsync(pdfStream, options, cancellationToken).ConfigureAwait(false);
				}
				catch (Exception ex) when (!(ex is OperationCanceledException))
				{
					throw new PdfProcessingException("Failed to render PDF pages to images.", ex);
				}
			}, cancellationToken).ConfigureAwait(false);
		}

		private static async Task<Stream[]> RenderAsync(Stream pdfStream, ImageConversionOptions options, CancellationToken cancellationToken)
		{
			byte[] pdfBytes = StreamHelpers.StreamToBytes(pdfStream);
			string? password = string.IsNullOrEmpty(options.Password) ? null : options.Password;
			var renderOptions = new RenderOptions(
				Dpi: options.Dpi,
				WithAnnotations: true,
				WithFormFill: true,
				BackgroundColor: SKColors.White);

			// Encoding dominates the run time and can run in parallel, so finished pages are encoded while the next ones
			// render. The semaphore bounds how many uncompressed pages exist at once.
			using var slots = new SemaphoreSlim(Math.Max(1, Math.Min(Environment.ProcessorCount, 8)));
			var encoders = new List<Task<Stream>>();
#pragma warning disable CA1416 // PDFium is available on Windows, Linux and macOS, the platforms this library supports.
			var pages = Conversion.ToImages(pdfBytes, password, renderOptions).GetEnumerator();
#pragma warning restore CA1416
			try
			{
				while (true)
				{
					await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
					if (!await RunExclusiveAsync(pages.MoveNext, cancellationToken).ConfigureAwait(false))
					{
						break;
					}

					var page = pages.Current;
					encoders.Add(Task.Run(() =>
					{
						try
						{
							using (page)
							{
								return Encode(page, options);
							}
						}
						finally
						{
							slots.Release();
						}
					}));
				}
			}
			catch
			{
				// The encoders still use the semaphore, so let them finish before it is disposed.
				await Task.WhenAll(encoders).ContinueWith(_ => { }, TaskScheduler.Default).ConfigureAwait(false);
				throw;
			}
			finally
			{
				await RunExclusiveAsync(() => { pages.Dispose(); return true; }, CancellationToken.None).ConfigureAwait(false);
			}

			return await Task.WhenAll(encoders).ConfigureAwait(false);
		}

		private static async Task<T> RunExclusiveAsync<T>(Func<T> action, CancellationToken cancellationToken)
		{
			await _pdfium.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				return action();
			}
			finally
			{
				_pdfium.Release();
			}
		}

		private static Stream Encode(SKBitmap page, ImageConversionOptions options)
		{
			using var pixmap = page.PeekPixels() ?? throw new InvalidOperationException("The rendered page has no accessible pixels.");
			// The background is opaque, so dropping the alpha channel loses nothing and gives smaller files.
			using var opaque = pixmap.WithAlphaType(SKAlphaType.Opaque);
			using var data = options.Format == ImageFormat.Png
				? opaque.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 6))
				: opaque.Encode(new SKJpegEncoderOptions(options.Quality));
			if (data == null)
			{
				throw new InvalidOperationException($"The page could not be encoded as {options.Format}.");
			}

			var output = new MemoryStream((int)data.Size);
			data.SaveTo(output);
			output.Position = 0;
			return output;
		}
	}
}
