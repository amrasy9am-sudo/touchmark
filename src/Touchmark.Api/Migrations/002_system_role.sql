-- The account a host gives us may be allowed to walk past row-level security, and nothing in the
-- code would show it. So no transaction uses that account's own rights: company work runs as tm_app,
-- and work above companies runs as tm_system. Neither can bypass the rules.
do $$ begin
  if not exists (select from pg_roles where rolname = 'tm_system') then create role tm_system nologin; end if;
  execute format('grant tm_system to %I', current_user);
end $$;
grant usage on schema public to tm_system;
grant select, insert, update, delete on all tables in schema public to tm_system;
grant usage on all sequences in schema public to tm_system;
revoke all on system_secret, schema_migration from tm_system;
create policy system_all on tenant to tm_system using (true) with check (true);
