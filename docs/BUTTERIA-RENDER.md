# Butteria backend / Render

Existing API and JWT tenant isolation are retained. The API's startup performs additive PostgreSQL DDL (no deletions). It assumes the existing tables are in public and existing columns have compatible types, particularly Orders.EstimatedDeliveryDate (date). Back up the DB and verify schema before enabling the shop. Existing shops without ShopSettings continue to accept the legacy checkout; slug butteria requires active settings and a valid email, city and postal code.

## Render environment
Keep ConnectionStrings__Default and Jwt__Secret. Add:
- Email__From: verified sender address
- Email__ResendApiKey: optional HTTPS Resend key (preferred on Render); existing SMTP settings are the fallback.
- Cloudinary__CloudName, Cloudinary__ApiKey, Cloudinary__ApiSecret
- Cors__Origins__N: exact Angular production origin (N is the next array index).

Never commit credentials.

## API
- PUT /api/admin/shop/settings (CompanyAdmin JWT): shopName, shopEmail, shippingPrice, freeShippingFrom, minimumOrderAmount, deliveryDaysMin, deliveryDaysMax, isActive. Set real shipping fees and delivery estimate before enabling.
- GET /api/public/butteria/shop/settings
- Existing product POST/PUT accept optional weightGrams, ingredients, allergens.
- POST /api/admin/shop/products/{id}/image: multipart/form-data, field file, JPG/PNG/WebP max 5 MB. Stores the primary Cloudinary URL and public ID.
- POST /api/public/butteria/shop/orders: existing customerName, customerPhone, address, note, items, plus customerEmail, city, postalCode. Items contain productId and quantity; prices and shipping calculated server-side.
- GET /api/admin/shop/orders/{id}: print-ready JSON with stored line items (frontend printing still required).
- PATCH /api/admin/shop/orders/{id}/status: { "status": "Shipped", "estimatedDeliveryDate": "2026-12-10", "trackingNumber": "optional" }. Sends a shipping email; date must be current/future.
- POST /api/admin/shop/orders/{id}/resend-email: manual retry for New or Shipped orders.

Email attempts are synchronous best-effort after the order is committed. A failed email does not roll back the purchase. Checkout returns emailSent (provider acceptance, not delivery). Manual retries can send duplicates. Durable outbox/ShopEmailLogs, gallery, category and stock APIs, and frontend printing are not implemented in this commit.

## Verification
Render health: /health; verify public products/settings and an authenticated admin request. Run dotnet build locally or in CI and test against a Neon branch before live checkout. No credentials or live database access are required for the source change.
