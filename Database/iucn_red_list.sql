ALTER TABLE animals
    ADD COLUMN IF NOT EXISTS iucn_status_source VARCHAR(20) NULL,
    ADD COLUMN IF NOT EXISTS iucn_assessment_id INT NULL,
    ADD COLUMN IF NOT EXISTS iucn_assessment_year SMALLINT NULL,
    ADD COLUMN IF NOT EXISTS iucn_red_list_version VARCHAR(12) NULL;