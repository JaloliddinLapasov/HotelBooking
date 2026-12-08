-- P12b: the separate database that owns guest balances and deposits.
CREATE TABLE IF NOT EXISTS accounts (
    guest_email text PRIMARY KEY,
    balance numeric(10,2) NOT NULL CHECK (balance >= 0),
    closed boolean NOT NULL DEFAULT false
);

ALTER TABLE accounts
    ADD COLUMN IF NOT EXISTS closed boolean NOT NULL DEFAULT false;

CREATE TABLE IF NOT EXISTS payments (
    reservation_id text PRIMARY KEY,
    guest_email text NOT NULL,
    amount numeric(10,2) NOT NULL CHECK (amount > 0)
);

CREATE TABLE IF NOT EXISTS charges (
    request_id text PRIMARY KEY,
    reservation_id text NOT NULL,
    guest_email text NOT NULL,
    kind text NOT NULL CHECK (kind IN ('charge', 'declined', 'refund', 'void')),
    amount numeric(10,2) NOT NULL CHECK (amount >= 0)
);

INSERT INTO accounts (guest_email, balance) VALUES
    ('maya@example.com', 500),
    ('omar@example.com', 500),
    ('nora@example.com', 500),
    ('ali@example.com', 100)
ON CONFLICT (guest_email) DO NOTHING;

INSERT INTO accounts (guest_email, balance)
SELECT format('guest%s%s@example.com', night, room), 500
FROM generate_series(1, 15) AS night
CROSS JOIN unnest(ARRAY['R7', 'R8']) AS room
ON CONFLICT (guest_email) DO NOTHING;
