ALTER TABLE animals
    ADD COLUMN IF NOT EXISTS danger_level VARCHAR(20) NULL,
    ADD COLUMN IF NOT EXISTS activity_pattern VARCHAR(20) NULL,
    ADD COLUMN IF NOT EXISTS skittishness VARCHAR(16) NULL,
    ADD COLUMN IF NOT EXISTS handling_ok TINYINT(1) NULL,
    ADD COLUMN IF NOT EXISTS range_kind VARCHAR(16) NULL;

UPDATE animals
SET range_kind = 'found_in'
WHERE range_kind IS NULL
  AND range_region IS NOT NULL
  AND TRIM(range_region) <> '';