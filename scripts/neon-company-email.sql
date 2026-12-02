BEGIN;

CREATE TABLE IF NOT EXISTS public."CompanyEmailSettings" (
    "CompanyId" uuid PRIMARY KEY REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
    "SenderEmail" varchar(254) NOT NULL,
    "SenderName" varchar(150) NOT NULL,
    "ReplyToEmail" varchar(254),
    "AdminEmail" varchar(254),
    "IsEnabled" boolean NOT NULL DEFAULT false,
    "UpdatedAt" timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS public."EmailTemplates" (
    "CompanyId" uuid NOT NULL REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
    "TemplateType" varchar(50) NOT NULL,
    "Subject" varchar(250) NOT NULL,
    "BodyText" text NOT NULL,
    "LogoUrl" varchar(2048),
    "PrimaryColor" varchar(7) NOT NULL DEFAULT '#304c37',
    "UpdatedAt" timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY ("CompanyId", "TemplateType")
);

CREATE TABLE IF NOT EXISTS public."CompanyEmailDeliveryLogs" (
    "Id" uuid PRIMARY KEY,
    "CompanyId" uuid NOT NULL REFERENCES public."Companies" ("Id") ON DELETE CASCADE,
    "TemplateType" varchar(50) NOT NULL,
    "Accepted" boolean NOT NULL,
    "Result" varchar(100) NOT NULL,
    "CreatedAt" timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS "IX_CompanyEmailDeliveryLogs_CompanyId_CreatedAt"
ON public."CompanyEmailDeliveryLogs" ("CompanyId", "CreatedAt");

COMMIT;
