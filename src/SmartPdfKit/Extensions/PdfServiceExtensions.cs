using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SmartPdfKit.Infrastructure.Helpers;
using SmartPdfKit.Interfaces;
using SmartPdfKit.Models;

namespace SmartPdfKit.Extensions
{
	/// <summary>
	/// Extension methods for <see cref="IPdfService"/> providing overloads for file paths and byte arrays.
	/// </summary>
	public static class PdfServiceExtensions
	{
		private const string DefaultImagePattern = "page_{0}.png";

		/// <summary>
		/// Merges multiple PDF files into a single output PDF file.
		/// </summary>
		public static async Task MergeAsync(
			this IPdfService service,
			IEnumerable<string> filePaths,
			string destinationPath,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (filePaths == null) throw new ArgumentNullException(nameof(filePaths));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			using var output = await CombineFilesAsync(filePaths, sources => service.MergeAsync(sources, cancellationToken)).ConfigureAwait(false);
			await StreamHelpers.WriteToFileAsync(output, destinationPath, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Splits a PDF file into multiple PDF files saved to a directory.
		/// </summary>
		public static async Task SplitAsync(
			this IPdfService service,
			string filePath,
			string outputDirectory,
			string fileNamePattern = "split_page_{0}.pdf",
			SplitOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Source file path cannot be empty.", nameof(filePath));
			if (string.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentException("Output directory cannot be empty.", nameof(outputDirectory));
			if (string.IsNullOrWhiteSpace(fileNamePattern)) throw new ArgumentException("Filename pattern cannot be empty.", nameof(fileNamePattern));

			Directory.CreateDirectory(outputDirectory);

			using var sourceStream = OpenFile(filePath);
			var splitStreams = (await service.SplitAsync(sourceStream, options, cancellationToken).ConfigureAwait(false)).ToList();
			await WriteNumberedFilesAsync(splitStreams, outputDirectory, fileNamePattern, "pdf", cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Compresses a PDF file and saves it to a destination.
		/// </summary>
		public static async Task CompressAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			CompressOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			await TransformFileAsync(sourcePath, destinationPath, source => service.CompressAsync(source, options, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Rotates pages of a PDF file and saves to a destination.
		/// </summary>
		public static async Task RotateAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			int rotationDegrees,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			await TransformFileAsync(sourcePath, destinationPath, source => service.RotateAsync(source, rotationDegrees, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Crops pages of a PDF file and saves to a destination.
		/// </summary>
		public static async Task CropAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			CropOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (options == null) throw new ArgumentNullException(nameof(options));

			await TransformFileAsync(sourcePath, destinationPath, source => service.CropAsync(source, options, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Removes pages from a PDF file and saves to a destination.
		/// </summary>
		public static async Task RemovePagesAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			IEnumerable<int> pageNumbers,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			await TransformFileAsync(sourcePath, destinationPath, source => service.RemovePagesAsync(source, pageNumbers, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Performs OCR on a PDF file.
		/// </summary>
		public static async Task<OcrResult> OcrAsync(
			this IPdfService service,
			string filePath,
			OcrOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("File path cannot be empty.", nameof(filePath));

			using var sourceStream = OpenFile(filePath);
			return await service.OcrAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts PDF pages to image files in a directory.
		/// </summary>
		public static async Task ConvertToImagesAsync(
			this IPdfService service,
			string pdfPath,
			string outputDirectory,
			string fileNamePattern = DefaultImagePattern,
			ImageConversionOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(pdfPath)) throw new ArgumentException("PDF path cannot be empty.", nameof(pdfPath));
			if (string.IsNullOrWhiteSpace(outputDirectory)) throw new ArgumentException("Output directory cannot be empty.", nameof(outputDirectory));
			if (string.IsNullOrWhiteSpace(fileNamePattern)) throw new ArgumentException("Filename pattern cannot be empty.", nameof(fileNamePattern));

			var format = options?.Format ?? ImageFormat.Png;
			if (format == ImageFormat.Jpeg && fileNamePattern == DefaultImagePattern)
			{
				// Do not label JPEG data as PNG when the caller did not choose a name.
				fileNamePattern = "page_{0}.jpg";
			}

			Directory.CreateDirectory(outputDirectory);

			using var sourceStream = OpenFile(pdfPath);
			var imageStreams = (await service.ConvertToImagesAsync(sourceStream, options, cancellationToken).ConfigureAwait(false)).ToList();
			await WriteNumberedFilesAsync(imageStreams, outputDirectory, fileNamePattern, format == ImageFormat.Png ? "png" : "jpg", cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts multiple image files into a single PDF file.
		/// </summary>
		public static async Task ConvertToPdfAsync(
			this IPdfService service,
			IEnumerable<string> imagePaths,
			string destinationPath,
			ImageToPdfOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (imagePaths == null) throw new ArgumentNullException(nameof(imagePaths));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			using var output = await CombineFilesAsync(imagePaths, sources => service.ConvertToPdfAsync(sources, options, cancellationToken)).ConfigureAwait(false);
			await StreamHelpers.WriteToFileAsync(output, destinationPath, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Extracts text from a PDF file.
		/// </summary>
		public static async Task<string> ConvertToTextAsync(
			this IPdfService service,
			string pdfPath,
			TextExtractionOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(pdfPath)) throw new ArgumentException("PDF path cannot be empty.", nameof(pdfPath));

			using var sourceStream = OpenFile(pdfPath);
			return await service.ConvertToTextAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts raw text to a PDF file.
		/// </summary>
		public static async Task ConvertTextToPdfAsync(
			this IPdfService service,
			string text,
			string destinationPath,
			TextToPdfOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (text == null) throw new ArgumentNullException(nameof(text));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));

			using var pdfStream = await service.ConvertTextToPdfAsync(text, options, cancellationToken).ConfigureAwait(false);
			await StreamHelpers.WriteToFileAsync(pdfStream, destinationPath, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Gets the document metadata of a PDF file.
		/// </summary>
		public static async Task<PdfMetadata> GetMetadataAsync(
			this IPdfService service,
			string filePath,
			string? password = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("File path cannot be empty.", nameof(filePath));

			using var sourceStream = OpenFile(filePath);
			return await service.GetMetadataAsync(sourceStream, password, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Sets the document metadata of a PDF file.
		/// </summary>
		public static async Task SetMetadataAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			PdfMetadata metadata,
			string? password = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (metadata == null) throw new ArgumentNullException(nameof(metadata));

			await TransformFileAsync(sourcePath, destinationPath, source => service.SetMetadataAsync(source, metadata, password, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Encrypts and protects a PDF file.
		/// </summary>
		public static async Task ProtectAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			ProtectionOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (options == null) throw new ArgumentNullException(nameof(options));

			await TransformFileAsync(sourcePath, destinationPath, source => service.ProtectAsync(source, options, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Decrypts a protected PDF file.
		/// </summary>
		public static async Task UnprotectAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			string password,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (password == null) throw new ArgumentNullException(nameof(password));

			await TransformFileAsync(sourcePath, destinationPath, source => service.UnprotectAsync(source, password, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Adds a text watermark to a PDF file.
		/// </summary>
		public static async Task AddWatermarkAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			WatermarkOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (options == null) throw new ArgumentNullException(nameof(options));

			await TransformFileAsync(sourcePath, destinationPath, source => service.AddWatermarkAsync(source, options, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Extracts specific page numbers from a PDF file.
		/// </summary>
		public static async Task ExtractPagesAsync(
			this IPdfService service,
			string sourcePath,
			string destinationPath,
			IEnumerable<int> pageNumbers,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path cannot be empty.", nameof(sourcePath));
			if (string.IsNullOrWhiteSpace(destinationPath)) throw new ArgumentException("Destination path cannot be empty.", nameof(destinationPath));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			await TransformFileAsync(sourcePath, destinationPath, source => service.ExtractPagesAsync(source, pageNumbers, cancellationToken), cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Helper to convert a Stream to byte[] asynchronously and dispose of the stream.
		/// </summary>
		private static async Task<byte[]> StreamToBytesAndDisposeAsync(Stream stream, CancellationToken cancellationToken)
		{
			if (stream == null) return Array.Empty<byte>();
			try
			{
				if (stream is MemoryStream ms)
				{
					return ms.ToArray();
				}
				using var msTemp = new MemoryStream();
				if (stream.CanSeek && stream.Position != 0)
				{
					stream.Position = 0;
				}
				await stream.CopyToAsync(msTemp, 81920, cancellationToken).ConfigureAwait(false);
				return msTemp.ToArray();
			}
			finally
			{
				stream.Dispose();
			}
		}

		/// <summary>
		/// Merges multiple PDF byte arrays into a single output PDF byte array.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytesList">The collection of PDF byte arrays to merge.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A byte array containing the merged PDF.</returns>
		public static async Task<byte[]> MergeAsync(
			this IPdfService service,
			IEnumerable<byte[]> pdfBytesList,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytesList == null) throw new ArgumentNullException(nameof(pdfBytesList));

			var streams = new List<Stream>();
			foreach (var bytes in pdfBytesList)
			{
				if (bytes == null) throw new ArgumentException("PDF byte array collection contains a null reference.", nameof(pdfBytesList));
				streams.Add(OpenBytes(bytes));
			}

			var pdfStream = await service.MergeAsync(streams, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(pdfStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Splits a single PDF byte array into multiple PDF byte arrays based on split options.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to split.</param>
		/// <param name="options">Options specifying how to split the PDF.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A collection of byte arrays, each representing a split PDF file.</returns>
		public static async Task<IEnumerable<byte[]>> SplitAsync(
			this IPdfService service,
			byte[] pdfBytes,
			SplitOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			var splitStreams = await service.SplitAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamsToBytesAndDisposeAsync(splitStreams, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Compresses a PDF byte array to reduce its file size.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to compress.</param>
		/// <param name="options">Compression options.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A compressed PDF byte array.</returns>
		public static async Task<byte[]> CompressAsync(
			this IPdfService service,
			byte[] pdfBytes,
			CompressOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			var compressedStream = await service.CompressAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(compressedStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Rotates the pages of a PDF document by a specified degree.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to rotate.</param>
		/// <param name="rotationDegrees">The rotation angle in degrees (must be a multiple of 90, e.g. 90, 180, 270).</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A rotated PDF byte array.</returns>
		public static async Task<byte[]> RotateAsync(
			this IPdfService service,
			byte[] pdfBytes,
			int rotationDegrees,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			var rotatedStream = await service.RotateAsync(sourceStream, rotationDegrees, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(rotatedStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Crops the pages of a PDF document using the specified boundaries.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to crop.</param>
		/// <param name="options">The crop area boundaries.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A cropped PDF byte array.</returns>
		public static async Task<byte[]> CropAsync(
			this IPdfService service,
			byte[] pdfBytes,
			CropOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (options == null) throw new ArgumentNullException(nameof(options));

			using var sourceStream = OpenBytes(pdfBytes);
			var croppedStream = await service.CropAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(croppedStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Removes the specified page numbers from a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array.</param>
		/// <param name="pageNumbers">The 1-based page numbers to remove.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A PDF byte array without the removed pages.</returns>
		public static async Task<byte[]> RemovePagesAsync(
			this IPdfService service,
			byte[] pdfBytes,
			IEnumerable<int> pageNumbers,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			using var sourceStream = OpenBytes(pdfBytes);
			var remainingStream = await service.RemovePagesAsync(sourceStream, pageNumbers, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(remainingStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Performs Optical Character Recognition (OCR) on a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to OCR.</param>
		/// <param name="options">The OCR configuration options.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>An OCR result containing text and optional searchable PDF stream.</returns>
		public static async Task<OcrResult> OcrAsync(
			this IPdfService service,
			byte[] pdfBytes,
			OcrOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			return await service.OcrAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts PDF pages into image byte arrays.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to convert.</param>
		/// <param name="options">The image conversion settings.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A collection of image byte arrays, one for each page.</returns>
		public static async Task<IEnumerable<byte[]>> ConvertToImagesAsync(
			this IPdfService service,
			byte[] pdfBytes,
			ImageConversionOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			var imageStreams = await service.ConvertToImagesAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamsToBytesAndDisposeAsync(imageStreams, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts multiple image byte arrays into a single PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="imageBytesList">The collection of image byte arrays.</param>
		/// <param name="options">Options for page size and scaling.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A byte array containing the generated PDF.</returns>
		public static async Task<byte[]> ConvertToPdfAsync(
			this IPdfService service,
			IEnumerable<byte[]> imageBytesList,
			ImageToPdfOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (imageBytesList == null) throw new ArgumentNullException(nameof(imageBytesList));

			var streams = new List<Stream>();
			foreach (var bytes in imageBytesList)
			{
				if (bytes == null) throw new ArgumentException("Image byte array collection contains a null reference.", nameof(imageBytesList));
				streams.Add(OpenBytes(bytes));
			}

			var pdfStream = await service.ConvertToPdfAsync(streams, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(pdfStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Extracts all readable text from a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to extract text from.</param>
		/// <param name="options">Options for text extraction.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The extracted text.</returns>
		public static async Task<string> ConvertToTextAsync(
			this IPdfService service,
			byte[] pdfBytes,
			TextExtractionOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			return await service.ConvertToTextAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Converts raw text to a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="text">The raw text to convert.</param>
		/// <param name="options">The text and formatting options.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A PDF byte array containing the generated PDF.</returns>
		public static async Task<byte[]> ConvertTextToPdfAsync(
			this IPdfService service,
			string text,
			TextToPdfOptions? options = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (text == null) throw new ArgumentNullException(nameof(text));

			var pdfStream = await service.ConvertTextToPdfAsync(text, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(pdfStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Gets the document metadata of a PDF.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array.</param>
		/// <param name="password">The PDF owner or user password if protected.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The PDF document metadata.</returns>
		public static async Task<PdfMetadata> GetMetadataAsync(
			this IPdfService service,
			byte[] pdfBytes,
			string? password = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));

			using var sourceStream = OpenBytes(pdfBytes);
			return await service.GetMetadataAsync(sourceStream, password, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Sets the document metadata of a PDF and returns the updated PDF byte array.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array.</param>
		/// <param name="metadata">The metadata values to apply.</param>
		/// <param name="password">The PDF owner password if protected.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The updated PDF byte array.</returns>
		public static async Task<byte[]> SetMetadataAsync(
			this IPdfService service,
			byte[] pdfBytes,
			PdfMetadata metadata,
			string? password = null,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (metadata == null) throw new ArgumentNullException(nameof(metadata));

			using var sourceStream = OpenBytes(pdfBytes);
			var outputStream = await service.SetMetadataAsync(sourceStream, metadata, password, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(outputStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Encrypts and protects a PDF document using passwords and permissions.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to protect.</param>
		/// <param name="options">The protection and encryption options.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The encrypted PDF byte array.</returns>
		public static async Task<byte[]> ProtectAsync(
			this IPdfService service,
			byte[] pdfBytes,
			ProtectionOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (options == null) throw new ArgumentNullException(nameof(options));

			using var sourceStream = OpenBytes(pdfBytes);
			var outputStream = await service.ProtectAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(outputStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Decrypts a protected PDF document and removes its passwords/permissions.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The encrypted PDF byte array.</param>
		/// <param name="password">The owner password of the PDF.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The decrypted PDF byte array.</returns>
		public static async Task<byte[]> UnprotectAsync(
			this IPdfService service,
			byte[] pdfBytes,
			string password,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (password == null) throw new ArgumentNullException(nameof(password));

			using var sourceStream = OpenBytes(pdfBytes);
			var outputStream = await service.UnprotectAsync(sourceStream, password, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(outputStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Adds a text watermark to the pages of a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array to watermark.</param>
		/// <param name="options">The watermark options.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>The watermarked PDF byte array.</returns>
		public static async Task<byte[]> AddWatermarkAsync(
			this IPdfService service,
			byte[] pdfBytes,
			WatermarkOptions options,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (options == null) throw new ArgumentNullException(nameof(options));

			using var sourceStream = OpenBytes(pdfBytes);
			var outputStream = await service.AddWatermarkAsync(sourceStream, options, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(outputStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Extracts specific page numbers from a PDF document.
		/// </summary>
		/// <param name="service">The PDF service instance.</param>
		/// <param name="pdfBytes">The PDF byte array.</param>
		/// <param name="pageNumbers">The 1-based page numbers to extract.</param>
		/// <param name="cancellationToken">A token to cancel the operation.</param>
		/// <returns>A PDF byte array containing only the extracted pages.</returns>
		public static async Task<byte[]> ExtractPagesAsync(
			this IPdfService service,
			byte[] pdfBytes,
			IEnumerable<int> pageNumbers,
			CancellationToken cancellationToken = default)
		{
			if (service == null) throw new ArgumentNullException(nameof(service));
			if (pdfBytes == null) throw new ArgumentNullException(nameof(pdfBytes));
			if (pageNumbers == null) throw new ArgumentNullException(nameof(pageNumbers));

			using var sourceStream = OpenBytes(pdfBytes);
			var outputStream = await service.ExtractPagesAsync(sourceStream, pageNumbers, cancellationToken).ConfigureAwait(false);
			return await StreamToBytesAndDisposeAsync(outputStream, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>
		/// Gets the searchable PDF as a byte array from the OCR result.
		/// </summary>
		/// <param name="ocrResult">The OCR result.</param>
		/// <returns>A byte array containing the searchable PDF document, or an empty byte array if not applicable.</returns>
		public static byte[] GetSearchablePdfBytes(this OcrResult ocrResult)
		{
			if (ocrResult == null) throw new ArgumentNullException(nameof(ocrResult));
			if (ocrResult.SearchablePdfStream == null) return Array.Empty<byte>();

			if (ocrResult.SearchablePdfStream is MemoryStream ms)
			{
				return ms.ToArray();
			}

			using (var msTemp = new MemoryStream())
			{
				if (ocrResult.SearchablePdfStream.CanSeek && ocrResult.SearchablePdfStream.Position != 0)
				{
					ocrResult.SearchablePdfStream.Position = 0;
				}
				ocrResult.SearchablePdfStream.CopyTo(msTemp);
				return msTemp.ToArray();
			}
		}

		/// <summary>
		/// Runs an operation on a file and writes the result to a file, which may be the source file itself.
		/// </summary>
		private static async Task TransformFileAsync(string sourcePath, string destinationPath, Func<Stream, Task<Stream>> operation, CancellationToken cancellationToken)
		{
			Stream output;
			using (var source = OpenFile(sourcePath))
			{
				output = await operation(source).ConfigureAwait(false);
			}

			using (output)
			{
				await StreamHelpers.WriteToFileAsync(output, destinationPath, cancellationToken).ConfigureAwait(false);
			}
		}

		/// <summary>
		/// Runs an operation that combines several files, which are closed again before the result is returned.
		/// </summary>
		private static async Task<Stream> CombineFilesAsync(IEnumerable<string> paths, Func<IEnumerable<Stream>, Task<Stream>> operation)
		{
			var sources = new List<Stream>();
			try
			{
				foreach (var path in paths)
				{
					sources.Add(OpenFile(path));
				}
				return await operation(sources).ConfigureAwait(false);
			}
			finally
			{
				foreach (var source in sources)
				{
					source.Dispose();
				}
			}
		}

		/// <summary>
		/// Writes each stream to its own numbered file and disposes all streams.
		/// </summary>
		private static async Task WriteNumberedFilesAsync(List<Stream> streams, string directory, string fileNamePattern, string defaultExtension, CancellationToken cancellationToken)
		{
			try
			{
				string pattern = EnsureNumbered(fileNamePattern, defaultExtension);
				for (int i = 0; i < streams.Count; i++)
				{
					string path = Path.Combine(directory, FormatName(pattern, i + 1));
					await StreamHelpers.WriteToFileAsync(streams[i], path, cancellationToken).ConfigureAwait(false);
				}
			}
			finally
			{
				foreach (var stream in streams)
				{
					stream.Dispose();
				}
			}
		}

		/// <summary>
		/// Adds a number to a pattern without a placeholder, because all files would overwrite each other otherwise.
		/// </summary>
		private static string EnsureNumbered(string pattern, string defaultExtension)
		{
			if (FormatName(pattern, 1) != FormatName(pattern, 2))
			{
				return pattern;
			}

			string extension = Path.GetExtension(pattern);
			return pattern.Substring(0, pattern.Length - extension.Length) + "_{0}" + (extension.Length > 0 ? extension : "." + defaultExtension);
		}

		private static string FormatName(string pattern, int number) => string.Format(CultureInfo.InvariantCulture, pattern, number);

		private static FileStream OpenFile(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

		/// <summary>
		/// Wraps bytes in a read-only stream that exposes its buffer, so that they do not have to be copied again.
		/// </summary>
		private static MemoryStream OpenBytes(byte[] bytes) => new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);

		/// <summary>
		/// Converts streams to byte arrays and disposes all of them.
		/// </summary>
		private static async Task<IEnumerable<byte[]>> StreamsToBytesAndDisposeAsync(IEnumerable<Stream> streams, CancellationToken cancellationToken)
		{
			var remaining = new Queue<Stream>(streams);
			var results = new List<byte[]>(remaining.Count);
			try
			{
				while (remaining.Count > 0)
				{
					results.Add(await StreamToBytesAndDisposeAsync(remaining.Dequeue(), cancellationToken).ConfigureAwait(false));
				}
				return results;
			}
			finally
			{
				foreach (var stream in remaining)
				{
					stream.Dispose();
				}
			}
		}
	}
}
