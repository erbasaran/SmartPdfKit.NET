namespace SmartPdfKit.Models
{
	/// <summary>
	/// Options for cropping PDF pages. The margins refer to the page as it is displayed, after rotation and any previous crop.
	/// </summary>
	public class CropOptions
	{
		/// <summary>
		/// Gets or sets the margin to cut off at the left.
		/// </summary>
		public double Left { get; set; }

		/// <summary>
		/// Gets or sets the margin to cut off at the top.
		/// </summary>
		public double Top { get; set; }

		/// <summary>
		/// Gets or sets the margin to cut off at the right.
		/// </summary>
		public double Right { get; set; }

		/// <summary>
		/// Gets or sets the margin to cut off at the bottom.
		/// </summary>
		public double Bottom { get; set; }

		/// <summary>
		/// Gets or sets a value indicating whether the margins are percentages (0-100) of the page size instead of points.
		/// </summary>
		public bool UsePercentage { get; set; }

		/// <summary>
		/// Gets or sets the optional password for password-protected PDF files.
		/// The owner password is required, and the resulting PDF is no longer encrypted.
		/// </summary>
		public string? Password { get; set; }
	}
}
