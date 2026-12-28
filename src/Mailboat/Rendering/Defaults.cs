namespace Mailboat.Rendering;

/// <summary>Mailboat's own sheet, before every other: a project's rule of any specificity but an element's own wins over it.</summary>
internal static class Defaults
{
    public const string Css = """
        .mailboat-body { margin: 0; padding: 0; width: 100%; -webkit-text-size-adjust: 100%; -ms-text-size-adjust: 100%; }
        .mailboat-heading { margin: 0 0 16px; font-size: 24px; line-height: 32px; }
        .mailboat-paragraph { margin: 0 0 16px; font-size: 16px; line-height: 24px; }
        .mailboat-anchor { color: #1d4ed8; text-decoration: underline; }
        .mailboat-button { display: inline-block; margin: 0 0 16px; padding: 12px 24px; background-color: #111827; color: #ffffff; font-size: 16px; line-height: 24px; text-align: center; text-decoration: none; }
        .mailboat-image { display: block; max-width: 100%; border: 0; outline: none; text-decoration: none; -ms-interpolation-mode: bicubic; }
        .mailboat-divider { margin: 24px 0; border: 0; border-top: 1px solid #e5e7eb; }
        @media (max-width: 600px) { .mailboat-stack { display: block; width: 100%; box-sizing: border-box; } }
        """;
}
