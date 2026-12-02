# ManUp web

Separate Angular app; existing Silk Shop and booking web remain unchanged. No frontend secret. Nginx forwards /api to the existing HTTPS Render backend, avoiding browser CORS. For local development npm install and npm start use the Angular proxy.

## Deploy on Render
1. New > Web Service (not Static Site), select maiddipa/saas-platform, branch main.
2. Name manup-web, Runtime Docker, Root Directory apps/manup-web, Dockerfile Path ./Dockerfile. Health Check Path /health. Set PORT=8080 if needed. No Cloudinary/JWT/DB secrets belong here.
3. Deploy. Visit generated URL; #admin opens administration.
4. Existing backend must be deployed including the shop identity endpoint. Create the company in Superadmin: Name ManUp, Slug manup, Type Shop, timezone Europe/Sarajevo. Create a CompanyAdmin for it. Log in using that account, set delivery fee and activate checkout, add products.
5. Cloudinary and email credentials remain on backend service. Verify guest checkout, admin order list, printing, shipping status, and email separately.

Hero is decorative CSS artwork, not a photograph of the actual product. No sample listings. Before going live, supply seller/contact, privacy, terms, cancellation/returns and product/allergen information as applicable. API supports one primary image per product; stock/category/gallery and durable email log APIs remain future work.

The nginx proxy uses the currently known backend hostname; if it changes, update nginx.conf and proxy.conf.json. Admin sessions are kept in sessionStorage. The frontend checks tenant identity before loading admin data.

ManUp uses the same shared SaaS database and API. Product volume is stored in the optional VolumeMl integer, in millilitres, independently of WeightGrams. The additive SQL is scripts/neon-manup.sql; the API also adds the column during startup. No products or prices are seeded. Configure the ManUp sender in Superadmin and verify its domain in Resend. The shop uses Bosnian and English UI; product content and email templates are entered by the tenant.
