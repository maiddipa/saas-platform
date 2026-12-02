namespace SaaS.Api.Models;
public sealed class CompanyEmailSettings
{
    public Guid CompanyId { get; set; }
    public string SenderEmail { get; set; } = "";
    public string SenderName { get; set; } = "";
    public string? ReplyToEmail { get; set; }
    public string? AdminEmail { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class EmailTemplate
{
    public Guid CompanyId { get; set; }
    public string TemplateType { get; set; } = "";
    public string Subject { get; set; } = "";
    public string BodyText { get; set; } = "";
    public string? LogoUrl { get; set; }
    public string PrimaryColor { get; set; } = "#304c37";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
public sealed class CompanyEmailDeliveryLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CompanyId { get; set; }
    public string TemplateType { get; set; } = "";
    public bool Accepted { get; set; }
    public string Result { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
