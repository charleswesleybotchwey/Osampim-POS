# Option 3 — free cloud trial (Render + Neon)

For demos, training and trying the system before buying a server. **Not for a live hotel**: free web services
sleep after a period without visitors (the first request then waits up to about a minute) and free plans can
change or end. Check both providers' current free-plan terms before relying on them.

1. **Database** — create a free PostgreSQL 16 database at Neon (neon.tech). Copy its host, database, user and
   password and write them as an Npgsql connection string:
   `Host=<host>;Database=<db>;Username=<user>;Password=<password>;SSL Mode=Require;Trust Server Certificate=true`
2. **App** — at render.com choose *New → Blueprint*, connect the GitHub repository; Render reads `render.yaml`
   from the repository root. When asked, paste the connection string into `ConnectionStrings__Default` and choose a
   first admin password for `Seed__AdminPassword`.
3. Render builds the Docker image (about 10 minutes) and gives an `https://osampim-xxxx.onrender.com` address.
   Log in as `admin` with that password; you will be asked to change it.

Moving the trial to a real server later: back up the Neon database with `pg_dump` and restore it on the new
server (`bash deploy/cloud-vps/restore.sh`), or simply start fresh.
