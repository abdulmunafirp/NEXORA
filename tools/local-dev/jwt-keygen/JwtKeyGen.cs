// Generates one RSA 3072-bit JWT signing key pair for local development (IdentityAndAuthentication.md §1.3).
// Usage (called by tools/local-dev/setup-jwt-keys.ps1):  dotnet run JwtKeyGen.cs -- <outputDir> <keyId>
// Writes <keyId>.private.pem (PKCS#8) and <keyId>.public.pem (SubjectPublicKeyInfo). Never overwrites a file.
// Author: admin@nexroa.com - Copyright (c) 2026 NEXORA
using System.Security.Cryptography;
using System.Text.RegularExpressions;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: JwtKeyGen <outputDir> <keyId>");
    return 2;
}

var outputDir = args[0];
var keyId = args[1];
if (!Regex.IsMatch(keyId, "^[a-z0-9][a-z0-9-]{2,63}$"))
{
    Console.Error.WriteLine("Key id must be 3-64 characters: lower-case letters, digits and '-'.");
    return 2;
}

Directory.CreateDirectory(outputDir);
var privatePath = Path.Combine(outputDir, $"{keyId}.private.pem");
var publicPath = Path.Combine(outputDir, $"{keyId}.public.pem");
if (File.Exists(privatePath) || File.Exists(publicPath))
{
    Console.Error.WriteLine($"Key files for '{keyId}' already exist; nothing written.");
    return 1;
}

using var rsa = RSA.Create(3072);
File.WriteAllText(privatePath, rsa.ExportPkcs8PrivateKeyPem());
File.WriteAllText(publicPath, rsa.ExportSubjectPublicKeyInfoPem());
Console.WriteLine(privatePath);
Console.WriteLine(publicPath);
return 0;
