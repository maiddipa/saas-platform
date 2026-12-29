# SaaS Platforma — Shop + Termini (bosanski)

Početni **multi-tenant SaaS** projekat sa **jednim .NET 10 Web API-jem**, **jednom PostgreSQL bazom** i **više odvojenih Angular 21 web aplikacija**. Svaka nova firma može imati vlastiti Angular web (klon odgovarajućeg predloška s vlastitim dizajnom i domenom), ali sve firme koriste isti API i isti skup tabela; podaci su razdvojeni po `CompanyId`.

## Struktura

```text
saas-platform/
├── backend/SaaS.Api/          ASP.NET Core, EF Core, PostgreSQL, JWT, API endpointi
├── apps/superadmin/           Vlasnik platforme kreira firme i administratore
├── apps/shop-web/             Web shop + admin proizvoda i narudžbi
├── apps/booking-web/          Zakazivanje termina + admin
├── docker-compose.yml         PostgreSQL + .NET API lokalno
├── .env.example               Primjer tajni za Docker Compose
└── docs/API-PRIMJERI.http     Primjeri HTTP zahtjeva
```

## Šta radi MVP

- **Super Admin:** email/lozinka, statistika, dodavanje firmi (`Shop`/`Booking`/`Autohaus`), aktiviranje/deaktiviranje, dodavanje admin korisnika.
- **Shop:** javni katalog, korpa, narudžba pouzećem, cijene u KM, admin proizvoda (dodavanje/uređivanje/skrivanje), fotografija preko HTTPS URL-a ili opcionalno Cloudinary unsigned upload, pregled narudžbi i promjena statusa (`New`, `Shipped`, `Completed`, `Cancelled`).
- **Termini:** javni odabir usluge/radnika/dana i slobodnog termina, rezervacija; admin usluga, radnika, radnog vremena, odsustava i otkazivanje termina. **Zabrana duplog zakazivanja** putem PostgreSQL advisory locka u transakciji.
- **Autohaus:** odvojeni tenant za auto-kuće; katalog vozila, auto-dijelovi, radionica, probne vožnje, početna dijagnostika, upiti kupaca i administracija statusa. Rezervacije provjeravaju preklapanje termina u transakciji i PostgreSQL advisory locku.
- **Odvajanje firmi:** `CompanyId` za admin API se čita iz provjerenog JWT tokena, nikada iz proizvoljnog parametra klijenta. Javni API dobija firmu preko jedinstvenog sluga, provjerava tip i aktivni status.

**Šta još nije implementirano:** Autohaus radno vrijeme i automatski obračun slobodnih termina, radni nalozi i evidencija popravki, plaćanje karticom, fakture/pretplate, email/SMS podsjetnici, Google OAuth, notifikacije, samostalna registracija firmi, automatizirano kreiranje webova, prilagodba pojedinačnih dizajna, ažuriranja postojećih termina i kompletna produkcijska zaštita. Ovo je početni projektni kod, ne gotov komercijalni sistem.

## Autohaus API

Javni API koristi slug firme:
- `GET /api/public/{slug}/autohaus/vehicles`
- `GET /api/public/{slug}/autohaus/vehicles/{id}`
- `GET /api/public/{slug}/autohaus/parts`
- `GET /api/public/{slug}/autohaus/workshop-services`
- `POST /api/public/{slug}/autohaus/test-drives`
- `POST /api/public/{slug}/autohaus/workshop-bookings` — prvi dolazak je uvijek dijagnostika; trajanje podešava administrator.
- `POST /api/public/{slug}/autohaus/inquiries`

Zaštićeni admin API (JWT CompanyAdmin, tenant ID iz tokena):
- `GET /api/admin/autohaus/identity`
- CRUD: `/vehicles`, `/parts`, `/workshop-services`
- `GET /bookings`, `PATCH /bookings/{id}/status`
- `GET /inquiries`, `PATCH /inquiries/{id}/status`

U Super Admin panelu kreirajte firmu tipa `Autohaus`, npr. naziv `Autohaus Žiga`, slug `autohaus-ziga`, vremenska zona `Europe/Sarajevo`, pa dodajte CompanyAdmin korisnika. Kreiranje Autohaus firme automatski dodaje početnu uslugu dijagnostike. Svaki endpoint provjerava tip i aktivni status firme; admin upiti koriste CompanyId iz provjerenog JWT tokena.

## 1. Pokretanje baze i API-ja (Docker)

Potrebni: Docker Desktop i Node.js **22.12+** (ili 20.19+). Angular 21 koristi TypeScript 5.9.

```bash
cd saas-platform
cp .env.example .env
```

U `.env` postavite svoj email, **jaku lozinku** (12+ znakova) i nasumičnu JWT tajnu (najmanje 32 bajta). **Nikada ne objavljujte `.env` na GitHubu.**

```bash
docker compose up -d --build
```

Lokalni API je na **http://localhost:5080**, a provjera `http://localhost:5080/health`. PostgreSQL je na `localhost:5433` (`saas/development_only`, **samo lokalno**). Na prvom pokretanju automatski se kreira baza/tabele i Super Admin iz `.env`.

Bez Dockera: instalirajte .NET SDK 10 i PostgreSQL; postavite `ConnectionStrings__Default`, `Jwt__Secret`, `Seed__SuperAdminEmail`, `Seed__SuperAdminPassword` kao environment varijable (dvostruka `_` umjesto `:`) i pokrenite:

```bash
cd backend/SaaS.Api
dotnet restore
dotnet run --urls http://localhost:5080
```

Za lokalnu Neon bazu: `ConnectionStrings__Default="Host=...;Database=...;Username=...;Password=...;SSL Mode=Require"` i **prazna baza**. `EnsureCreated` nije sistem migracija; prije pravog puštanja u rad preći na EF Core migrations i sigurnosne procedure backup/restore.

## 2. Pokretanje webova (tri terminala)

```bash
cd apps/superadmin
npm install
npm start
# http://localhost:4200
```

```bash
cd apps/shop-web
npm install
npm start
# http://localhost:4201
```

```bash
cd apps/booking-web
npm install
npm start
# http://localhost:4202
```

U `apps/*/src/app/config.ts` podešava se `apiUrl`, a na webovima firmi i `companySlug` te `companyName`.

## 3. Prvo podešavanje

1. Otvorite **http://localhost:4200** i prijavite se Super Admin podacima iz `.env`.
2. Kreirajte **Silk Shop**, vrsta `Shop`, slug `silk-shop`.
3. Kreirajte **Dr. Strukan**, vrsta `Booking`, slug `dr-strukan`.
4. Za svaku firmu dodajte njenog administratora (poseban email i jaku lozinku).
5. Na **http://localhost:4201** otvorite Administraciju i dodajte proizvode. Javni kupci sada mogu naručivati pouzećem.
6. Na **http://localhost:4202** u Administraciji dodajte najmanje jednu uslugu, radnika i radno vrijeme. Javni posjetioci tada mogu rezervisati termin.

Kod nove firme kreirajte njen zapis u Super Adminu, a zatim deployajte **zaseban frontend** (kopija shop-web ili booking-web) sa njenim slugom/domenom. Nije potreban novi API ni baza.

## Cloudinary (opcionalno)

U `apps/shop-web/src/app/config.ts` postavite `cloudinary.cloudName` i `cloudinary.unsignedUploadPreset`. Kod kreira unsigned upload direktno u Cloudinary i čuva `secure_url` u proizvodu. **Unsigned preset mora biti ograničen** (npr. dozvoljeni tipovi, veličine, folder, moderacija) jer je vrijednost javna u frontend kodu. U produkciji je sigurniji potpisani upload uz server-side verifikaciju.

## Produkcijski deploy

- **Backend na Render:** Docker deploy iz `backend/SaaS.Api`, port `8080`. Postavite `ConnectionStrings__Default` sa Neon connection stringom (SSL), `Jwt__Secret` i `Cors__Origins__0`, `Cors__Origins__1`, ... za sve dozvoljene web domene. `Seed__...` samo prilikom inicijalnog kreiranja Super Admin korisnika.
- **Webovi na Cloudflare Pages:** za svaki web zasebni projekt i root `apps/superadmin`, `apps/shop-web` ili `apps/booking-web`; build `npm ci` (ako postoji lockfile) ili `npm install && npm run build`, output `dist/superadmin/browser`, `dist/shop-web/browser`, `dist/booking-web/browser`. Prije builda promijenite `apiUrl` i konfiguraciju firme.
- **Domena:** na Cloudflare Pages dodajte vlastitu domenu svake firme; ne morate mijenjati backend rute.

## Sigurnost i produkcijski poslovi

- HTTPS, jaki JWT secret i admin lozinke; ne postavljati tajne u Angular konfiguraciju.
- Ova početna verzija čuva JWT u browser `localStorage`. Za ozbiljnu produkciju: secure HttpOnly cookies + CSRF zaštita, refresh/logout/revocation, MFA za Super Admin, audit log.
- Tenant izolacija je implementirana u API upitima; dodati **automatizirane cross-tenant integration testove**, a po potrebi PostgreSQL Row-Level Security kao drugi sloj.
- Zamijeniti `EnsureCreated` pravilnim **EF migracijama** prije prve produkcijske šeme; migracije i backup posebno testirati.
- Dodati CAPTCHA/rate limit po firmi za javne forme, GDPR/privacy/terms, saglasnost i rokove čuvanja ličnih podataka, spam kontrolu, email potvrde i monitoringe.
- Backend podržava vremensku zonu firme (`Europe/Sarajevo` je početna), datumi termina se čuvaju u UTC. DST nepostojeći/dvosmisleni početni termini preskaču se.
- Pretpostavka MVP-a: svaki radnik može raditi sve usluge, cijena je u KM i plaća se pouzećem; nema upravljanja zalihama.

## Primjeri API-ja

Pogledajte `docs/API-PRIMJERI.http`. API koristi standardni JSON; enum polja su tekst (`Shop`, `Booking`, `Monday`, `Confirmed`, ...). Nema unesenih pravih kredencijala u izvorni kod.

## Status

**Izvorni kod je pripremljen, ali nije ovdje kompajliran ni pokrenut** jer okruženje za izradu nema .NET SDK ni pristup registru paketa za `npm install`. Testirajte `docker compose up -d --build` i `npm install && npm run build` lokalno prije deploymenta.
