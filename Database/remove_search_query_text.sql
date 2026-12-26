-- Clear historical terms before dropping the column so raw query values are no longer retained.
UPDATE searches SET query_text = '' WHERE query_text <> '';

ALTER TABLE searches DROP COLUMN IF EXISTS query_text;