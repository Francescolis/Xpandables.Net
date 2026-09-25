# Pending adjustments

Breakages in other libraries of the repository caused by the System.Net (Xpandables.Net) 10.1.0 review. The
review does not edit other projects: each row below is fixed during the review of the library that owns the
location, and the row is removed in that same change.

| Project | Location | API | Replacement |
|---|---|---|---|
| AspNetCore.Net | AspNetCore.Net/DependencyInjection/ServiceCollectionExtensions.cs:60-64 | `DateOnlyJsonConverter`, `NullableDateOnlyJsonConverter`, `TimeOnlyJsonConverter`, `NullableTimeOnlyJsonConverter` (doc sample, `// Culture-aware converters`) | Delete the five lines; System.Text.Json handles `DateOnly`/`TimeOnly` natively |
| System.Rests | System.Rests/RestSettings.cs:225 | Doc remark naming a non-existent `System.MimeTypes` namespace | `System.Net.Mime.MediaTypeNames` |
| System.Rests.Tests | System.Rests.Tests/RestMimeTests.cs:1-186 | `MimeTypes.GetMimeType` (whole test class) | Delete the class; test `FileExtensionContentTypeProvider` instead if System.Rests needs extension lookup |
