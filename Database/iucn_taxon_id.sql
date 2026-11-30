-- Run locally first; apply on the live database only after a backup and explicit approval.
ALTER TABLE animals
    ADD COLUMN IF NOT EXISTS iucn_taxon_id INT NULL;