namespace Microsoft.EntityFrameworkCore
{
	/// <summary>Stands in for EF Core's attribute of the same full name.</summary>
	[AttributeUsage(AttributeTargets.Property)]
	public sealed class UnicodeAttribute(bool unicode = true) : Attribute
	{
		public bool IsUnicode { get; } = unicode;
	}
}
