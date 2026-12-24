namespace SmartPdfKit.Models
{
	/// <summary>
	/// Options for compressing a PDF document.
	/// </summary>
	public class CompressOptions
	{
		/// <summary>
		/// Gets or sets a value indicating whether content streams should be compressed (FlateDecode). Default is true.
		/// </summary>
		public bool CompressContentStreams { get; set; } = true;

		/// <summary>
		/// Gets or sets the JPEG quality (1 to 100) for re-compressing gray and RGB images. Default is 75.
		/// Null or 0 keeps all images as they are.
		/// </summary>
		public int? ImageQuality { get; set; } = 75;

		/// <summary>
		/// Gets or sets a value indicating whether unused objects and metadata should be stripped. Default is false.
		/// </summary>
		public bool RemoveMetadata { get; set; } = false;

		/// <summary>
		/// Gets or sets the maximum dimension (width or height) in pixels for images.
		/// Images larger than this will be downscaled when they are re-compressed. Default is 1000; 0 means no limit.
		/// </summary>
		public int MaxImageDimension { get; set; } = 1000;

		/// <summary>
		/// Gets or sets the optional password for password-protected PDF files.
		/// The owner password is required, and the resulting PDF is no longer encrypted.
		/// </summary>
		public string? Password { get; set; }
	}
}
