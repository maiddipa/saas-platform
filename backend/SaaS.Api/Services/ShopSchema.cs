using Microsoft.EntityFrameworkCore;
using SaaS.Api.Data;

namespace SaaS.Api.Services;

// Additive upgrade for the existing EnsureCreated-based PostgreSQL database.
// Do not drop or rewrite existing columns or tables.
public static class ShopSchema
{
    public static async Task EnsureAsync(AppDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE public."Products"
                ADD COLUMN IF NOT EXISTS "CloudinaryPublicId" text,
                ADD COLUMN IF NOT EXISTS "WeightGrams" integer,
                ADD COLUMN IF NOT EXISTS "VolumeMl" integer,
                ADD COLUMN IF NOT EXISTS "Ingredients" text,
                ADD COLUMN IF NOT EXISTS "Allergens" text;
            ALTER TABLE public."Orders"
                ADD COLUMN IF NOT EXISTS "CustomerEmail" text,
                ADD COLUMN IF NOT EXISTS "City" text,
                ADD COLUMN IF NOT EXISTS "PostalCode" text,
                ADD COLUMN IF NOT EXISTS "ShippingPrice" numeric(12,2) NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS "EstimatedDeliveryDate" date,
                ADD COLUMN IF NOT EXISTS "ShippedAtUtc" timestamptz,
                ADD COLUMN IF NOT EXISTS "DeliveredAtUtc" timestamptz,
                ADD COLUMN IF NOT EXISTS "TrackingNumber" text;
            CREATE TABLE IF NOT EXISTS public."ShopSettings" (
                "Id" uuid PRIMARY KEY,
                "CompanyId" uuid NOT NULL UNIQUE REFERENCES public."Companies" ("Id"),
                "ShopName" varchar(200) NOT NULL,
                "ShopEmail" varchar(255),
                "Currency" varchar(3) NOT NULL DEFAULT 'BAM',
                "ShippingPrice" numeric(10,2),
                "FreeShippingFrom" numeric(10,2),
                "MinimumOrderAmount" numeric(10,2) DEFAULT 0,
                "DeliveryDaysMin" integer DEFAULT 2,
                "DeliveryDaysMax" integer DEFAULT 5,
                "CashOnDelivery" boolean NOT NULL DEFAULT true,
                "IsActive" boolean NOT NULL DEFAULT false,
                "CreatedAt" timestamptz NOT NULL DEFAULT now(),
                "UpdatedAt" timestamptz NOT NULL DEFAULT now()
            );
            """);
    }
}
