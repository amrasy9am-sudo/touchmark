-- A running job says every few seconds that it is still alive. One that has gone quiet lost its server, and is taken up again.
alter table job add column seen_at timestamptz;
drop index job_next;
create index job_next on job (run_after) where state in ('waiting', 'running');
