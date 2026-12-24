using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;

namespace SmartPdfKit.Builder
{
	/// <summary>
	/// A fluent builder API to queue and execute multiple PDF operations in sequence.
	/// </summary>
	/// <remarks>
	/// Saving runs the queued operations and clears the queue. Operations queued afterwards continue from the saved result.
	/// </remarks>
	public class SmartPdfEditor : IDisposable
	{
		private const int CopyBufferSize = 81920;

		private readonly IPdfService _pdfService;
		private readonly List<Func<Stream, CancellationToken, Task<Stream>>> _pipeline = new();

		// The current document. Owned streams (opened files and private views of earlier results) are disposed by the editor.
		private Stream _currentStream;
		private bool _ownsStream;

		private SmartPdfEditor(Stream sourceStream, IPdfService pdfService, bool ownsStream)
		{
			_currentStream = sourceStream ?? throw new ArgumentNullException(nameof(sourceStream));
			_pdfService = pdfService ?? throw new ArgumentNullException(nameof(pdfService));
			_ownsStream = ownsStream;
		}

		/// <summary>
		/// Opens a PDF from a stream for fluent editing. The caller keeps ownership of the stream.
		/// </summary>
		/// <param name="sourceStream">The PDF source stream.</param>
		/// <param name="pdfService">The PDF service instance to execute operations.</param>
		public static SmartPdfEditor Open(Stream sourceStream, IPdfService pdfService)
		{
			return new SmartPdfEditor(sourceStream, pdfService, ownsStream: false);
		}

		/// <summary>
		/// Opens a PDF file from path for fluent editing.
		/// </summary>
		/// <param name="filePath">The path of the source PDF file.</param>
		/// <param name="pdfService">The PDF service instance to execute operations.</param>
		public static SmartPdfEditor Open(string filePath, IPdfService pdfService)
		{
			if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("File path cannot be empty.", nameof(filePath));
			if (pdfService == null) throw new ArgumentNullException(nameof(pdfService));
			var fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
			return new SmartPdfEditor(fileStream, pdfService, ownsStream: true);
		}

		/// <summary>
		/// Queues a rotation operation.
		/// </summary>
		public SmartPdfEditor Rotate(int degrees)
		{
			_pipeline.Add((stream, token) => _pdfService.RotateAsync(stream, degrees, token));
			return this;
		}

		/// <summary>
		/// Queues a crop operation.
		/// </summary>
		public SmartPdfEditor Crop(CropOptions options)
		{
			if (options == null) throw new ArgumentNullException(nameof(options));
			_pipeline.Add((stream, token) => _pdfService.CropAsync(stream, options, token));
			return this;
		}

		/// <summary>
		/// Queues a page removal operation.
		/// </summary>
		public SmartPdfEditor RemovePages(IEnumerable<int> pageNumbers)
		{
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));
			var pages = pageNumbers.ToArray();
			_pipeline.Add((stream, token) => _pdfService.RemovePagesAsync(stream, pages, token));
			return this;
		}

		/// <summary>
		/// Queues a compression operation.
		/// </summary>
		public SmartPdfEditor Compress(CompressOptions? options = null)
		{
			_pipeline.Add((stream, token) => _pdfService.CompressAsync(stream, options, token));
			return this;
		}

		/// <summary>
		/// Queues a watermark operation.
		/// </summary>
		public SmartPdfEditor AddWatermark(WatermarkOptions options)
		{
			if (options == null) throw new ArgumentNullException(nameof(options));
			_pipeline.Add((stream, token) => _pdfService.AddWatermarkAsync(stream, options, token));
			return this;
		}

		/// <summary>
		/// Queues a metadata update.
		/// </summary>
		public SmartPdfEditor SetMetadata(PdfMetadata metadata)
		{
			if (metadata == null) throw new ArgumentNullException(nameof(metadata));
			_pipeline.Add((stream, token) => _pdfService.SetMetadataAsync(stream, metadata, null, token));
			return this;
		}

		/// <summary>
		/// Queues an encryption/protection operation. Queue it last, because other operations cannot open the protected result.
		/// </summary>
		public SmartPdfEditor Protect(ProtectionOptions options)
		{
			if (options == null) throw new ArgumentNullException(nameof(options));
			_pipeline.Add((stream, token) => _pdfService.ProtectAsync(stream, options, token));
			return this;
		}

		/// <summary>
		/// Queues a decryption operation. Queue it first when the source PDF is protected.
		/// </summary>
		/// <param name="password">The owner password of the PDF.</param>
		public SmartPdfEditor Unprotect(string password)
		{
			if (password == null) throw new ArgumentNullException(nameof(password));
			_pipeline.Add((stream, token) => _pdfService.UnprotectAsync(stream, password, token));
			return this;
		}

		/// <summary>
		/// Queues a page extraction operation.
		/// </summary>
		public SmartPdfEditor ExtractPages(IEnumerable<int> pageNumbers)
		{
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));
			var pages = pageNumbers.ToArray();
			_pipeline.Add((stream, token) => _pdfService.ExtractPagesAsync(stream, pages, token));
			return this;
		}

		/// <summary>
		/// Executes the pipeline of operations and returns the resulting PDF stream.
		/// The stream belongs to the caller and stays valid after the editor is disposed.
		/// </summary>
		public async Task<Stream> SaveAsync(CancellationToken cancellationToken = default)
		{
			var steps = _pipeline.ToArray();
			_pipeline.Clear();

			var active = _currentStream;
			foreach (var step in steps)
			{
				Stream next;
				try
				{
					next = await step(active, cancellationToken).ConfigureAwait(false);
				}
				finally
				{
					// Dispose intermediate streams to save memory
					if (!ReferenceEquals(active, _currentStream))
					{
						active.Dispose();
					}
				}
				active = next;
			}

			if (ReferenceEquals(active, _currentStream))
			{
				// Nothing was changed. The source is not the caller's to dispose, so hand out a copy.
				if (active.CanSeek)
				{
					active.Position = 0;
				}
				var copy = new MemoryStream();
				await active.CopyToAsync(copy, CopyBufferSize, cancellationToken).ConfigureAwait(false);
				copy.Position = 0;
				active = copy;
			}

			// Continue from a private view of the result, because the caller may dispose the returned stream at any time.
			byte[] result = StreamHelpers.StreamToBytes(active, out int length);
			ReplaceCurrentStream(new MemoryStream(result, 0, length, writable: false, publiclyVisible: true));
			if (active.CanSeek)
			{
				active.Position = 0;
				return active;
			}
			active.Dispose();
			return new MemoryStream(result, 0, length, writable: false, publiclyVisible: true);
		}

		/// <summary>
		/// Executes the pipeline of operations and writes the resulting PDF to a file path, which may be the opened file.
		/// </summary>
		public async Task SaveAsync(string destinationPath, CancellationToken cancellationToken = default)
		{
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			using var outputStream = await SaveAsync(cancellationToken).ConfigureAwait(false);
			await StreamHelpers.WriteToFileAsync(outputStream, destinationPath, cancellationToken).ConfigureAwait(false);
		}

		/// <inheritdoc/>
		public void Dispose()
		{
			if (_ownsStream)
			{
				_currentStream.Dispose();
			}
			GC.SuppressFinalize(this);
		}

		private void ReplaceCurrentStream(Stream stream)
		{
			if (_ownsStream)
			{
				_currentStream.Dispose();
			}
			_currentStream = stream;
			_ownsStream = true;
		}
	}
}
