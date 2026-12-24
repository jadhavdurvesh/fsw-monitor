# Shared database (for later)

The Windows app and the Android app currently save everything on their own device. This folder prepares a
**shared database** so both apps (and later a website or a second laptop) see the same sessions and calibrations.

I picked **Supabase** (hosted Postgres with login and file storage, free tier is enough). Any Postgres works.

## What is ready now
- `supabase/schema.sql`: tables `devices`, `sessions`, `samples`, `calibrations`, a private storage bucket
  `sessions` for the CSV files, and row-level security so each user only sees their own data.
- A hook in both apps, **disabled**: `CloudSync` (Kotlin, `core/CloudSync.kt`) and `ICloudSync` (C#, `Core/CloudSync.cs`).
  The apps call it when a session is saved and when a calibration changes. Today it is `NoCloudSync`, which does nothing,
  so nothing leaves the device.

## What turning it on will need (not done yet)
1. Create a free project at supabase.com, run `supabase/schema.sql` in the SQL Editor.
2. Copy the project URL and the **anon** key (Project settings > API). The anon key is safe inside the apps because of row-level security.
   Never put the `service_role` key in an app.
3. Add login (Supabase Auth, email + password is the simplest) so rows get an `owner`.
4. Write `SupabaseSync` in each app that implements the hook:
   - `onSessionSaved`: insert a row in `sessions` (the unique `owner + file_name` makes re-uploads safe), insert the readings into `samples`
     in batches of about 1000 rows, optionally upload the CSV to the `sessions` bucket.
   - `onCalibrationChanged`: insert a row in `calibrations`.
   - Keep a small "not uploaded yet" queue on the device so it also works with no internet in the workshop.
5. Optional: on start, download the newest `calibrations` row per channel so both apps use the same calibration.

## Decisions to make before building it
- One shared account for the whole lab, or one per person? (the schema is per user; sharing inside a team needs a `team_id`)
- Upload the readings as rows (queryable, charts in a website) or only the CSV files (simpler, cheaper)? The schema allows both.
- Should a calibration done on one device automatically apply on the other?

Typical size: a 10-minute run at 2 Hz is about 1200 rows, so the free tier holds a lot of runs.
