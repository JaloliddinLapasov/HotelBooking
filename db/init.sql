-- Rooms owns the rooms table and Reservations owns reservations; there is no
-- cross-module foreign key.
CREATE TABLE IF NOT EXISTS rooms (
    number text PRIMARY KEY,
    type text NOT NULL
);

CREATE TABLE IF NOT EXISTS reservations (
    id text PRIMARY KEY,
    guest_name text NOT NULL,
    guest_email text NOT NULL,
    room text NOT NULL,
    check_in date NOT NULL,
    check_out date NOT NULL,
    status text NOT NULL CHECK (status IN ('Confirmed', 'Cancelled')),
    CHECK (check_out > check_in)
);

CREATE TABLE IF NOT EXISTS idempotency_keys (
    key text PRIMARY KEY,
    request_hash text NOT NULL,
    reservation_id text,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE EXTENSION IF NOT EXISTS btree_gist;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'reservations_no_overlapping_confirmed'
          AND conrelid = 'reservations'::regclass
    ) THEN
        ALTER TABLE reservations
            ADD CONSTRAINT reservations_no_overlapping_confirmed
            EXCLUDE USING gist (
                room WITH =,
                daterange(check_in, check_out, '[)') WITH &&
            )
            WHERE (status = 'Confirmed');
    END IF;
END
$$;

CREATE SEQUENCE IF NOT EXISTS reservation_id_seq START WITH 101;
SELECT setval(
    'reservation_id_seq',
    GREATEST(
        COALESCE(
            (SELECT MAX(substring(id FROM 2)::bigint)
             FROM reservations
             WHERE id ~ '^R[0-9]+$'),
            100
        ),
        100
    ),
    true
);

INSERT INTO rooms (number, type) VALUES
    ('R7', 'Standard'),
    ('R8', 'Deluxe')
ON CONFLICT (number) DO NOTHING;
