-- FSW Monitor shared database (Supabase / Postgres)
-- Run this once in the Supabase dashboard: SQL Editor > New query > paste > Run.
-- Nothing in the apps uses it yet (see docs/DATABASE.md). It is ready for when you turn sync on.

create extension if not exists "pgcrypto";

-- one row per ESP32 / test rig
create table if not exists public.devices (
  id          uuid primary key default gen_random_uuid(),
  owner       uuid not null default auth.uid() references auth.users(id) on delete cascade,
  name        text not null,                 -- for example FSW-Monitor-1A2B
  created_at  timestamptz not null default now()
);

-- one row per experiment run (summary only, the readings are in public.samples)
create table if not exists public.sessions (
  id            uuid primary key default gen_random_uuid(),
  owner         uuid not null default auth.uid() references auth.users(id) on delete cascade,
  device_id     uuid references public.devices(id) on delete set null,
  started_at    timestamptz not null,
  duration_s    double precision,
  sample_count  integer,
  max_t1        double precision,
  max_t2        double precision,
  max_force     double precision,
  max_vib       double precision,
  source        text check (source in ('android', 'windows')),   -- which app uploaded it
  file_name     text,                                             -- the CSV name, also used to avoid duplicates
  notes         text,
  created_at    timestamptz not null default now(),
  unique (owner, file_name)
);

-- the readings. Same columns as the CSV files.
create table if not exists public.samples (
  session_id  uuid not null references public.sessions(id) on delete cascade,
  idx         integer not null,              -- 0,1,2... order inside the run
  t           real not null,                 -- seconds since start
  t1          real, dt1 real, t2 real, dt2 real,
  force       real, x real, y real, z real, vib real,
  raw_t1      real, raw_t2 real, raw_force real,
  primary key (session_id, idx)
);

-- every calibration the apps make (history). The newest row per channel is the current one.
create table if not exists public.calibrations (
  id          uuid primary key default gen_random_uuid(),
  owner       uuid not null default auth.uid() references auth.users(id) on delete cascade,
  device_id   uuid references public.devices(id) on delete set null,
  channel     text not null check (channel in ('Temperature 1', 'Temperature 2', 'Force')),
  method      text not null,                 -- 2-point, Zero (offset only), Reset
  gain        double precision not null,
  "offset"    double precision not null,
  detail      text,
  source      text check (source in ('android', 'windows')),
  created_at  timestamptz not null default now()
);

create index if not exists sessions_owner_started on public.sessions (owner, started_at desc);
create index if not exists calibrations_owner_created on public.calibrations (owner, channel, created_at desc);

-- ---------------- security: every user only sees their own rows ----------------
alter table public.devices      enable row level security;
alter table public.sessions     enable row level security;
alter table public.samples      enable row level security;
alter table public.calibrations enable row level security;

create policy "own devices"      on public.devices      for all using (owner = auth.uid()) with check (owner = auth.uid());
create policy "own sessions"     on public.sessions     for all using (owner = auth.uid()) with check (owner = auth.uid());
create policy "own calibrations" on public.calibrations for all using (owner = auth.uid()) with check (owner = auth.uid());
create policy "own samples"      on public.samples      for all
  using      (exists (select 1 from public.sessions s where s.id = session_id and s.owner = auth.uid()))
  with check (exists (select 1 from public.sessions s where s.id = session_id and s.owner = auth.uid()));

-- ---------------- optional: keep the original CSV files too ----------------
insert into storage.buckets (id, name, public) values ('sessions', 'sessions', false) on conflict do nothing;
create policy "own session files" on storage.objects for all
  using      (bucket_id = 'sessions' and (storage.foldername(name))[1] = auth.uid()::text)
  with check (bucket_id = 'sessions' and (storage.foldername(name))[1] = auth.uid()::text);
