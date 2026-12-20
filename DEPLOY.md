# SchoolCore ko free mein deploy karna (Render + Neon)

Is guide se app bina koi paisa diye online chal jayega:

| Kya | Kahan | Free limit (Dec 2026) |
|---|---|---|
| App (backend + frontend ek saath, Docker) | [Render](https://render.com) free web service | 750 ghante/mahina, 15 min idle par so jaata hai |
| Database (PostgreSQL) | [Neon](https://neon.com) free plan | 1 GB storage, 100 compute-hours/mahina |
| Tests, deploy, backup | GitHub Actions | Public repo ke liye free |

> Free plans badalte rehte hain. Sign up karte waqt ek baar unki pricing page check kar lena.

Kul time: lagbhag 30–45 minute (pehli baar).

---

## Step 0 — Code `main` branch par laao

Deploy sirf `main` branch se hoga, aur tabhi hoga jab saare tests pass hon.

1. GitHub par repo kholo → **Pull requests** → **New pull request** → base: `main`, compare: `feature` → **Create pull request**.
2. Saare checks green hone do, phir **Merge pull request**.

---

## Step 1 — Database banao (Neon)

1. <https://neon.com> par **Sign up** → "Continue with GitHub".
2. **Create project**:
   - Project name: `schoolcore`
   - Postgres version: **17**
   - Region: **AWS Asia Pacific (Singapore)** — India ke sabse paas.
3. Project ke **Dashboard → Connect** par jao:
   - **Connection pooling** wala toggle **OFF** karo (direct connection chahiye).
   - Connection string copy karo. Kuch aisa dikhega:
     `postgresql://neondb_owner:xxxxxxxx@ep-xxxx-xxxx.ap-southeast-1.aws.neon.tech/neondb?sslmode=require`
4. Ise kahin safe jagah (notepad) mein rakh lo. **Ye password hai — kisi ko mat bhejna, GitHub par commit mat karna.**

---

## Step 2 — App deploy karo (Render)

1. <https://render.com> par **Sign up** → "GitHub" se.
2. **New + → Web Service** → apni repo `SchoolCore` choose karo (pehli baar GitHub access dena padega).
3. Settings:
   - **Name:** `schoolcore` (URL banega `https://schoolcore.onrender.com`; naam pehle se liya ho to kuch aur rakho)
   - **Region:** Singapore
   - **Branch:** `main`
   - **Language / Runtime:** **Docker** (Dockerfile repo ke root mein hai, Render khud pakad lega)
   - **Instance Type:** **Free**
4. **Environment Variables** mein ye daalo (Add Environment Variable):

   | Key | Value |
   |---|---|
   | `ConnectionStrings__DefaultConnection` | Step 1 wala Neon connection string |
   | `Jwt__Key` | "Generate" button dabao (ya kam se kam 40 random characters) |
   | `ReverseProxy__Enabled` | `true` |
   | `Bootstrap__SuperAdminUsername` | apna admin username, jaise `owner` |
   | `Bootstrap__SuperAdminPassword` | strong password: 8+ characters, ek capital, ek small letter, ek number |

5. **Advanced** mein:
   - **Health Check Path:** `/api/health`
   - **Auto-Deploy:** **Off** (deploy GitHub se tests pass hone ke baad hoga — Step 4)
6. **Create Web Service**. Pehli build 5–10 minute legi. Logs mein `Created bootstrap SuperAdmin` dikhe to samjho ho gaya.
7. Upar diya URL kholo (`https://<naam>.onrender.com`) → login page aana chahiye.

---

## Step 3 — Pehla login aur safai

1. Bootstrap username/password se login karo.
2. Upar right menu → **Change password** → naya password rakho.
3. Render → service → **Environment** → `Bootstrap__SuperAdminPassword` **delete** karo → Save. (Ab ye kabhi kaam nahi aayega; user pehle se bana hua hai.)
4. App mein: **School Config** → **Set up new school**. Wizard ek-ek karke school, classes (Nursery–Class 12 quick fill),
   har class ki monthly tuition, transport (optional) aur pehla Admin banata hai; har step turant save hota hai, adhoora
   setup baad mein **Continue setup** se poora karo. Phir Staff users, charge rules set karo aur students add/import karo.
   (Built-in charge types — Tuition, Transport, Admission Fee — app start hote hi apne aap ban jaate hain.)

---

## Step 4 — Automatic deploy (sirf tests pass hone par)

1. Render → service → **Settings → Deploy Hook** → URL copy karo.
2. GitHub repo → **Settings → Secrets and variables → Actions → Secrets → New repository secret**:
   - Name: `RENDER_DEPLOY_HOOK_URL`, Value: copy kiya URL.

Ab har baar `main` par push/merge hoga → GitHub tests + Docker check chalayega → sab pass hua tabhi Render par naya version jayega. Koi test fail hua to deploy nahi hoga.

---

## Step 5 — App ko school time mein jagaaye rakho (optional, recommended)

Free Render app 15 minute koi use na kare to so jaata hai, aur agli baar khulne mein ~1 minute lagta hai.

1. GitHub repo → **Settings → Secrets and variables → Actions → Variables → New repository variable**:
   - Name: `APP_URL`, Value: `https://<naam>.onrender.com`
2. Bas. Workflow **Keep app awake** subah ~6:30 se raat ~8:30 (IST), Mon–Sat, har 10 minute app ko ping karega.
   Ye sirf `/api/health` call karta hai jo database ko nahi chhuta, isliye Neon ka free compute bachta hai.

> GitHub kabhi-kabhi scheduled runs late chalata hai, aur 60 din repo mein koi activity na ho to band kar deta hai.
> Alternative: <https://cron-job.org> (free) par `https://<naam>.onrender.com/api/health` ka har 10 minute ka job bana do.

---

## Step 6 — Weekly backup (zaroor karo)

Repo public hai, isliye backup **encrypt** hoke save hota hai.

1. GitHub → **Settings → Secrets and variables → Actions → Secrets**, do secrets banao:
   - `BACKUP_DATABASE_URL` = Neon connection string (Step 1 wala)
   - `BACKUP_PASSPHRASE` = ek lamba password (jaise 5–6 words ka sentence). **Isko kahin likh ke safe rakho — iske bina backup kabhi restore nahi hoga.**
2. GitHub → **Actions → Database backup → Run workflow** → ek baar haath se chala ke dekho ki green ho.
3. Har Monday subah ~2 baje (IST) automatic backup banega, 90 din tak rakha jaayega (Actions → us run → Artifacts).

Har backup ke baad wahi job backup ko ek throwaway PostgreSQL 17 mein **restore karke check** karta hai (har table ki
row count aur latest migration live database se match honi chahiye). Match na ho to job **laal (fail)** ho jaata hai —
GitHub email bhejega. Log mein sirf table ke naam aur counts dikhte hain, data/password kabhi nahi.

### Backup se restore kaise karein

Apne computer par chahiye: **PostgreSQL 17 client tools** (`psql`, `pg_restore`) aur **gpg** (Git for Windows ke
Git Bash mein gpg pehle se hai). Windows par tools `C:\Program Files\PostgreSQL\17\bin` mein hon to script khud dhundh
leta hai; kahin aur hon to `export PG_BIN="/c/path/to/bin"`.

1. GitHub → **Actions → Database backup** → jis din ka backup chahiye us run par jao → **Artifacts** se
   `schoolcore-YYYY-MM-DD.dump.gpg` download karo (zip aata hai, unzip karo).
2. **Naya khaali database banao** (sabse safe): Neon → apna project → **Branches → New branch** (ya Databases → New
   database). Uska connection string copy karo. Live database par seedha restore mat karo jab tak pakka na ho.
3. Repo folder mein Git Bash kholo aur pehle **dry run** karo — passphrase maangega (type karte waqt dikhega nahi),
   backup kholke check karega aur batayega ki target khaali hai ya nahi. Kuch badlega nahi:

   ```bash
   bash scripts/restore-backup.sh --dry-run schoolcore-2026-12-07.dump.gpg "postgresql://...naye database ka URL..."
   ```

4. Sab theek ho to **restore** karo (ek hi transaction mein — fail hua to database jaisa tha waisa rahega):

   ```bash
   bash scripts/restore-backup.sh schoolcore-2026-12-07.dump.gpg "postgresql://...naye database ka URL..."
   ```

   Aakhir mein har table ki row count aur latest migration dikhegi. Inhe app ke data se mila lo (students, payments).
5. App ko naye database par chalana ho to Render → **Environment** mein `ConnectionStrings__DefaultConnection` ko naye URL se badlo → Save
   (app restart hoga).

Kaam ki baatein:

- Passphrase har baar type nahi karna to `export BACKUP_PASSPHRASE='...'` kar do (terminal band karte hi chala jaata
  hai). Script passphrase ya database URL kabhi print nahi karta; decrypt ki hui file temp folder mein banti hai aur
  khatam hote hi delete ho jaati hai.
- Target database mein pehle se tables hon to script **mana kar dega** (exit code 3). Jaan-boojh ke purane database
  ke upar likhna ho tabhi `--force` lagao — backup wali tables drop karke dobara banengi.
- Kisi database ki sirf counts dekhni hon: `bash scripts/restore-backup.sh --summary "postgresql://..."`.
- Exit codes: 0 = theek, 1 = error (galat passphrase, connection, restore fail), 3 = target khaali nahi, 4 =
  verification fail.

---

## Free plan ki limits — kab paisa lagana padega

- **Pehli request slow:** app so gaya ho to ~1 minute. Step 5 se school time mein ye nahi hoga.
- **Render free bandwidth** kam hai (reports ke hisaab se 5 GB/mahina). Ek school ke liye kaafi hai.
- **Neon 1 GB storage:** ek school ke kai saal ke data ke liye kaafi. Bharne lage to Neon paid plan ya purana audit log saaf karna.
- Render khud kehta hai free plan production ke liye nahi hai — koi uptime guarantee nahi.
  Jab school paise dene lage: Render ka paid instance (~$7/mahina se) le lo — sone wala problem khatam.

---

## Problem aaye to

| Dikkat | Kya karein |
|---|---|
| Render build fail | Render → Logs dekho. Pehle GitHub Actions mein "Docker image build + smoke test" green hai ya nahi check karo. |
| `A database connection string is required` | `ConnectionStrings__DefaultConnection` variable galat/khali hai. |
| `A JWT signing key is required` / `must be at least 32 bytes long` | `Jwt__Key` set karo aur lamba rakho ("Generate" button). |
| Login ke baad turant logout / login nahi hota | URL `https://` se kholo; `ReverseProxy__Enabled=true` set hai check karo. |
| Login "Too many failed login attempts" | 10 minute ruko (galat password ki suraksha). |
| Pehla admin nahi bana | Logs mein `Bootstrap` warning padho — password rules (8+ chars, capital, small, number) poore karo, phir service **Manual Deploy → Restart**. Ye sirf tab chalta hai jab database mein koi user na ho. |
