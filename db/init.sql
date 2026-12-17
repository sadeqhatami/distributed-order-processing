CREATE TABLE orders (
    id uuid PRIMARY KEY,
    request_key varchar(100) UNIQUE NOT NULL,
    sku varchar(100) NOT NULL,
    quantity integer NOT NULL CHECK (quantity BETWEEN 1 AND 10000),
    status text NOT NULL DEFAULT 'accepted' CHECK (status IN ('accepted','processed'))
);
CREATE TABLE outbox (
    id uuid PRIMARY KEY REFERENCES orders(id),
    payload jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    published_at timestamptz
);
CREATE INDEX ix_outbox_pending ON outbox(created_at) WHERE published_at IS NULL;
