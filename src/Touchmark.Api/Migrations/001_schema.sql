-- Touchmark, first schema. Every company table carries tenant_id and is protected by row-level security.
create table tenant (
  id uuid primary key default gen_random_uuid(),
  name text not null,
  is_demo boolean not null default false,
  expires_at timestamptz,
  created_at timestamptz not null default now()
);

-- Content-addressed file store. Rows are only reachable through a document of the same company.
create table blob (sha256 bytea primary key check (length(sha256) = 32), content bytea not null, created_at timestamptz not null default now());

create table app_user (
  tenant_id uuid not null references tenant(id) on delete cascade,
  id uuid not null default gen_random_uuid(),
  name text not null, initials text not null, email text not null,
  role text not null check (role in ('clerk','storekeeper','finance_manager','finance_director','managing_director','administrator','auditor')),
  state text not null default 'active' check (state in ('active','invited','ended')),
  access_ends date, last_seen timestamptz,
  primary key (tenant_id, id), unique (tenant_id, email)
);

-- Looked up before the company is known, so it has no row-level rule. Only a hash of the token is kept.
create table user_session (
  token_hash bytea primary key,
  tenant_id uuid not null, user_id uuid not null,
  created_at timestamptz not null default now(), last_used timestamptz not null default now(), expires_at timestamptz not null,
  foreign key (tenant_id, user_id) references app_user (tenant_id, id) on delete cascade
);

create table passkey_credential (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), user_id uuid not null,
  credential_id bytea not null, public_key bytea not null, counter bigint not null default 0, device_name text not null, created_at timestamptz not null default now(),
  primary key (tenant_id, id), unique (tenant_id, credential_id),
  foreign key (tenant_id, user_id) references app_user (tenant_id, id) on delete cascade
);
create table passkey_challenge (
  tenant_id uuid not null, user_id uuid not null, purpose text not null, challenge bytea not null, expires_at timestamptz not null,
  primary key (tenant_id, user_id, purpose),
  foreign key (tenant_id, user_id) references app_user (tenant_id, id) on delete cascade
);
create table delegation (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), from_user uuid not null, to_user uuid not null,
  starts_on date not null, ends_on date not null check (ends_on >= starts_on), check (from_user <> to_user),
  primary key (tenant_id, id),
  foreign key (tenant_id, from_user) references app_user (tenant_id, id) on delete cascade,
  foreign key (tenant_id, to_user) references app_user (tenant_id, id) on delete cascade
);

create table supplier (
  tenant_id uuid not null references tenant(id) on delete cascade, id uuid not null default gen_random_uuid(),
  name text not null, registration_no text, tax_no text, terms_days int not null default 30 check (terms_days between 0 and 180),
  state text not null default 'good' check (state in ('good','new','blocked')), block_reason text,
  delivery_allowance numeric(18,2) not null default 0,
  contact_name text, contact_phone text, contact_email text, contact_added_by text, contact_added_at timestamptz not null default now(),
  created_at timestamptz not null default now(),
  primary key (tenant_id, id), unique (tenant_id, name)
);
create table supplier_bank_account (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), supplier_id uuid not null,
  bank text not null, number_encrypted bytea not null, last4 text not null check (last4 ~ '^[0-9]{4}$'), fingerprint text not null,
  state text not null check (state in ('verified','pending','retired','refused')), source text not null, created_at timestamptz not null default now(),
  primary key (tenant_id, id),
  foreign key (tenant_id, supplier_id) references supplier (tenant_id, id) on delete cascade
);
create unique index one_verified_account on supplier_bank_account (tenant_id, supplier_id) where state = 'verified';

create table bank_change (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), supplier_id uuid not null, old_account uuid, new_account uuid not null, invoice_id uuid,
  state text not null default 'open' check (state in ('open','waiting','live','cancelled','fraud')),
  opened_at timestamptz not null default now(),
  caller_id uuid, call_note text, called_at timestamptz,
  evidence_name text, evidence_by uuid, evidence_at timestamptz,
  agreed_by uuid, agreed_at timestamptz, live_from timestamptz, closed_at timestamptz,
  primary key (tenant_id, id),
  foreign key (tenant_id, supplier_id) references supplier (tenant_id, id) on delete cascade,
  foreign key (tenant_id, new_account) references supplier_bank_account (tenant_id, id),
  constraint two_people check (agreed_by is null or (caller_id is not null and agreed_by <> caller_id)),
  constraint evidence_before_agreement check (agreed_by is null or evidence_at is not null),
  constraint a_full_day check (live_from is null or live_from >= agreed_at + interval '24 hours')
);
create unique index one_open_change on bank_change (tenant_id, supplier_id) where state in ('open','waiting');

create table purchase_order (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), number text not null, supplier_id uuid not null,
  state text not null default 'sent' check (state in ('waiting_approval','sent','closed')),
  cost_centre text not null default 'General stock', account_code text not null default '5000', needed_by date, placed_on date not null default current_date,
  raised_by uuid, approved_by uuid, close_reason text, created_at timestamptz not null default now(),
  primary key (tenant_id, id), unique (tenant_id, number),
  foreign key (tenant_id, supplier_id) references supplier (tenant_id, id),
  check (approved_by is null or raised_by is null or approved_by <> raised_by)
);
create table purchase_order_line (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), order_id uuid not null, line_no int not null,
  item text not null, unit text not null default 'unit', quantity numeric(18,4) not null check (quantity > 0), unit_price numeric(18,4) not null check (unit_price >= 0),
  primary key (tenant_id, id), unique (tenant_id, order_id, line_no),
  foreign key (tenant_id, order_id) references purchase_order (tenant_id, id) on delete cascade
);
create table goods_receipt (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), number text not null, order_id uuid not null,
  received_at timestamptz not null default now(), received_by uuid, note text, client_key text, corrects uuid,
  primary key (tenant_id, id), unique (tenant_id, number), unique (tenant_id, client_key),
  foreign key (tenant_id, order_id) references purchase_order (tenant_id, id) on delete cascade
);
create table goods_receipt_line (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), receipt_id uuid not null, order_line_id uuid not null,
  received numeric(18,4) not null, refused numeric(18,4) not null default 0 check (refused >= 0), reason text,
  primary key (tenant_id, id),
  foreign key (tenant_id, receipt_id) references goods_receipt (tenant_id, id) on delete cascade,
  foreign key (tenant_id, order_line_id) references purchase_order_line (tenant_id, id)
);
create table item_alias (
  tenant_id uuid not null, supplier_id uuid not null, their_name text not null, item text not null, uses int not null default 1,
  primary key (tenant_id, supplier_id, their_name),
  foreign key (tenant_id, supplier_id) references supplier (tenant_id, id) on delete cascade
);

create table document (
  tenant_id uuid not null references tenant(id) on delete cascade, id uuid not null default gen_random_uuid(),
  sha256 bytea not null references blob(sha256), name text not null, content_type text not null, size int not null check (size > 0),
  source text not null check (source in ('upload','email','sample','e_invoice')), pages int not null default 1,
  state text not null default 'stored' check (state in ('stored','reading','read','refused','other')), message text,
  uploaded_by uuid, created_at timestamptz not null default now(),
  primary key (tenant_id, id)
);
create table document_page (
  tenant_id uuid not null, document_id uuid not null, page int not null, width int not null, height int not null, image bytea not null, picture_hash bigint,
  primary key (tenant_id, document_id, page),
  foreign key (tenant_id, document_id) references document (tenant_id, id) on delete cascade
);

create table invoice (
  tenant_id uuid not null references tenant(id) on delete cascade, id uuid not null default gen_random_uuid(),
  document_id uuid, supplier_id uuid, number text not null check (length(number) between 1 and 60),
  clean_number text generated always as (upper(regexp_replace(number, '[\s\-/.]', '', 'g'))) stored,
  invoice_date date, due_date date, order_number text,
  bank_last4 text, bank_fingerprint text, bank_encrypted bytea, bank_name text,
  subtotal numeric(18,2) not null default 0, tax numeric(18,2) not null default 0, delivery numeric(18,2) not null default 0, total numeric(18,2) not null default 0,
  should_pay numeric(18,2),
  state text not null default 'reading' check (state in ('received','reading','needs_reading','checking','on_hold','waiting_approval','approved','exported','rejected')),
  mark text not null default '000000' check (mark ~ '^[01xw]{6}$'),
  version int not null default 1, rules_version int, source text not null default 'upload',
  received_at timestamptz not null default now(), approved_at timestamptz, exported_at timestamptz, export_batch_id uuid,
  touches int not null default 0, stopped_amount numeric(18,2), stopped_cause text, not_copy_of uuid[] not null default '{}',
  reject_reason text, credit_number text, credit_amount numeric(18,2) check (credit_amount > 0),
  primary key (tenant_id, id),
  foreign key (tenant_id, supplier_id) references supplier (tenant_id, id),
  foreign key (tenant_id, document_id) references document (tenant_id, id),
  constraint paid_needs_facts check (state in ('received','reading','needs_reading','rejected') or (invoice_date is not null and due_date is not null)),
  constraint total_adds_up check (state not in ('waiting_approval','approved','exported') or abs(subtotal + tax + delivery - total) <= 0.05),
  constraint five_before_approval check (state <> 'waiting_approval' or mark ~ '^11111'),
  constraint closed_when_approved check (state not in ('approved','exported') or mark = '111111')
);
-- A second copy may exist only while it is stopped. It can never become a second live invoice.
create unique index one_live_invoice on invoice (tenant_id, supplier_id, clean_number) where state in ('waiting_approval','approved','exported');
create index invoice_list on invoice (tenant_id, state, due_date);
create index invoice_recent on invoice (tenant_id, received_at desc);
create table invoice_line (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), invoice_id uuid not null, line_no int not null,
  description text not null, quantity numeric(18,4) not null check (quantity > 0), unit text, unit_price numeric(18,4) not null, discount numeric(18,2) not null default 0, amount numeric(18,2) not null,
  order_line_id uuid, chosen_by_person boolean not null default false,
  primary key (tenant_id, id), unique (tenant_id, invoice_id, line_no),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade,
  foreign key (tenant_id, order_line_id) references purchase_order_line (tenant_id, id)
);
create table match_allocation (
  tenant_id uuid not null, invoice_line_id uuid not null, order_line_id uuid not null, quantity numeric(18,4) not null check (quantity > 0),
  primary key (tenant_id, invoice_line_id),
  foreign key (tenant_id, invoice_line_id) references invoice_line (tenant_id, id) on delete cascade,
  foreign key (tenant_id, order_line_id) references purchase_order_line (tenant_id, id)
);
create index allocation_by_order on match_allocation (tenant_id, order_line_id);

create table extraction_run (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), document_id uuid not null, invoice_id uuid, reader text not null, milliseconds int not null, created_at timestamptz not null default now(),
  primary key (tenant_id, id),
  foreign key (tenant_id, document_id) references document (tenant_id, id) on delete cascade
);
create table field_reading (
  tenant_id uuid not null, invoice_id uuid not null, field text not null,
  original text, value text, certainty text not null check (certainty in ('sure','fairly','unsure')), reason text,
  page int, box real[], settled boolean not null default false, corrected_by uuid, corrected_at timestamptz,
  primary key (tenant_id, invoice_id, field),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table invoice_touch (
  tenant_id uuid not null, invoice_id uuid not null, user_id uuid not null, how text not null, at timestamptz not null default now(),
  primary key (tenant_id, invoice_id, user_id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table invoice_event (
  tenant_id uuid not null, id bigint generated always as identity, invoice_id uuid not null, at timestamptz not null default now(),
  title text not null, detail text not null default '', tone text not null default 'plain', actor text not null default 'System', state text,
  primary key (tenant_id, id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table invoice_note (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), invoice_id uuid not null, text text not null check (length(text) between 1 and 1000), user_id uuid, author text not null, at timestamptz not null default now(),
  primary key (tenant_id, id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table check_run (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), invoice_id uuid not null, invoice_version int not null, rules_version int not null, at timestamptz not null default now(),
  primary key (tenant_id, id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table check_result (
  tenant_id uuid not null, run_id uuid not null, side int not null check (side between 1 and 6), state text not null, sentence text not null, cause text, difference numeric(18,2),
  primary key (tenant_id, run_id, side),
  foreign key (tenant_id, run_id) references check_run (tenant_id, id) on delete cascade
);
create table check_line (
  tenant_id uuid not null, run_id uuid not null, line_no int not null, order_line_id uuid, sentence text not null, passed boolean not null,
  may_bill numeric(18,4), pay_quantity numeric(18,4), should_pay numeric(18,2), over_by numeric(18,2), extra_quantity numeric(18,4), price_gap numeric(18,2), price_limit numeric(18,2),
  primary key (tenant_id, run_id, line_no),
  foreign key (tenant_id, run_id) references check_run (tenant_id, id) on delete cascade
);
create table exception_case (
  tenant_id uuid not null, invoice_id uuid not null, cause text not null, sentence text not null, more int not null default 0, difference numeric(18,2),
  owner_id uuid, opened_at timestamptz not null default now(), next_step text, next_on date, closed_at timestamptz,
  primary key (tenant_id, invoice_id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create index open_cases on exception_case (tenant_id, opened_at) where closed_at is null;

create table rule_version (
  tenant_id uuid not null references tenant(id) on delete cascade, number int not null, state text not null check (state in ('draft','active','retired')),
  bands jsonb not null, price_percent numeric(6,4) not null check (price_percent between 0 and 0.25), price_cap numeric(18,2) not null check (price_cap >= 0),
  note text, proposed_by uuid, agreed_by uuid, active_from timestamptz, created_at timestamptz not null default now(),
  primary key (tenant_id, number), check (agreed_by is null or agreed_by <> proposed_by)
);
create unique index one_active_rule on rule_version (tenant_id) where state = 'active';
create unique index one_draft_rule on rule_version (tenant_id) where state = 'draft';

create table approval_decision (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), invoice_id uuid not null, invoice_version int not null, role text not null, user_id uuid not null,
  decision text not null check (decision in ('approve','reject')), reason text, method text not null, at timestamptz not null default now(), undone_at timestamptz,
  primary key (tenant_id, id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade,
  foreign key (tenant_id, user_id) references app_user (tenant_id, id)
);
create table approval_question (
  tenant_id uuid not null, id uuid not null default gen_random_uuid(), invoice_id uuid not null, asked_by uuid not null, question text not null, answer text, at timestamptz not null default now(), answered_at timestamptz,
  primary key (tenant_id, id),
  foreign key (tenant_id, invoice_id) references invoice (tenant_id, id) on delete cascade
);
create table export_batch (
  tenant_id uuid not null references tenant(id) on delete cascade, id uuid not null default gen_random_uuid(), number int not null,
  count int not null check (count > 0), control_total numeric(18,2) not null, file text not null, sha256 bytea not null,
  state text not null default 'sent' check (state in ('sent','received','cancelled')), created_by uuid, created_at timestamptz not null default now(), received_at timestamptz,
  primary key (tenant_id, id), unique (tenant_id, number)
);
alter table invoice add foreign key (tenant_id, export_batch_id) references export_batch (tenant_id, id);

create table audit_entry (
  tenant_id uuid not null references tenant(id) on delete cascade, sequence bigint not null, at timestamptz not null, actor text not null, action text not null, record text not null, detail text not null,
  prev_seal bytea not null, seal bytea not null check (length(seal) = 32),
  primary key (tenant_id, sequence)
);
create table job (
  id bigint generated always as identity primary key, tenant_id uuid not null references tenant(id) on delete cascade, kind text not null, target uuid not null,
  state text not null default 'waiting' check (state in ('waiting','running','done','stuck')), tries int not null default 0, run_after timestamptz not null default now(),
  started_at timestamptz, finished_at timestamptz, message text, created_at timestamptz not null default now()
);
create index job_next on job (run_after) where state = 'waiting';

-- The runtime role. It owns nothing, cannot bypass the rules, and cannot rewrite history.
do $$ begin
  if not exists (select from pg_roles where rolname = 'tm_app') then create role tm_app nologin; end if;
  execute format('grant tm_app to %I', current_user);
end $$;
grant usage on schema public to tm_app;
grant select, insert, update, delete on all tables in schema public to tm_app;
grant usage on all sequences in schema public to tm_app;
revoke update, delete, truncate on audit_entry from tm_app;
revoke update, delete, truncate on approval_question, invoice_event, invoice_note, check_run, check_result, check_line from tm_app;
grant update on approval_question to tm_app;
revoke insert, update, delete, truncate on tenant from tm_app;

do $$ declare t text; begin
  for t in select c.table_name from information_schema.columns c join information_schema.tables x using (table_schema, table_name)
           where c.table_schema = 'public' and c.column_name = 'tenant_id' and x.table_type = 'BASE TABLE' and c.table_name not in ('user_session','job') loop
    execute format('alter table %I enable row level security', t);
    execute format('alter table %I force row level security', t);
    execute format('create policy own_company on %I using (tenant_id = current_setting(''app.tenant_id'')::uuid) with check (tenant_id = current_setting(''app.tenant_id'')::uuid)', t);
  end loop;
end $$;
alter table tenant enable row level security;
alter table tenant force row level security;
create policy own_company on tenant to tm_app using (id = current_setting('app.tenant_id')::uuid);
create policy owner_all on tenant to current_user using (true) with check (true);

-- Settings the application makes for itself. The runtime role has no access.
create table system_secret (name text primary key, value bytea not null);
revoke all on system_secret from tm_app;
