namespace SmartPdfKit.Models
{
	/// <summary>
	/// Options for encrypting and protecting a PDF. At least one password is required.
	/// </summary>
	public class ProtectionOptions
	{
		/// <summary>
		/// Gets or sets the password required to open the PDF.
		/// </summary>
		public string? UserPassword { get; set; }

		/// <summary>
		/// Gets or sets the password required to edit permissions or decrypt the file.
		/// Without it, anyone who can open the PDF can also remove the restrictions.
		/// </summary>
		public string? OwnerPassword { get; set; }

		/// <summary>
		/// Gets or sets the encryption algorithm. Default is <see cref="PdfEncryption.Aes128"/>, which every common reader supports.
		/// </summary>
		public PdfEncryption Encryption { get; set; } = PdfEncryption.Aes128;

		/// <summary>
		/// Gets or sets a value indicating whether printing is permitted. Default is true.
		/// </summary>
		public bool PermitPrint { get; set; } = true;

		/// <summary>
		/// Gets or sets a value indicating whether modifying content is permitted, including inserting, deleting and rotating pages. Default is true.
		/// </summary>
		public bool PermitModify { get; set; } = true;

		/// <summary>
		/// Gets or sets a value indicating whether copying content is permitted. Default is true.
		/// </summary>
		public bool PermitCopy { get; set; } = true;
	}
}
