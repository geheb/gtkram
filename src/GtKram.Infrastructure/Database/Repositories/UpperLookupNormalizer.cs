using Microsoft.AspNetCore.Identity;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace GtKram.Infrastructure.Database.Repositories;

internal sealed class UpperLookupNormalizer : ILookupNormalizer
{
    private readonly IdnMapping _idn = new();

    [return: NotNullIfNotNull("email")]
    public string? NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email)
        ? null
        : _idn.GetAscii(email.ToUpperInvariant());

    [return: NotNullIfNotNull("name")]
    public string? NormalizeName(string? name) => 
        name?.ToUpperInvariant();
}
