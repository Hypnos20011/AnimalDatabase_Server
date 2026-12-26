-- Run the preflight queries first and resolve every returned group before applying either ALTER statement.
-- The unique index creation will fail if duplicate nonblank scientific names remain.

SELECT
    a.id,
    a.common_name,
    a.scientific_name,
    LOWER(TRIM(a.scientific_name)) COLLATE utf8mb4_bin AS normalized_scientific_name
FROM animals a
WHERE a.scientific_name IS NOT NULL AND TRIM(a.scientific_name) <> ''
  AND LOWER(TRIM(a.scientific_name)) COLLATE utf8mb4_bin IN (
      SELECT LOWER(TRIM(scientific_name)) COLLATE utf8mb4_bin
      FROM animals
      WHERE scientific_name IS NOT NULL AND TRIM(scientific_name) <> ''
      GROUP BY LOWER(TRIM(scientific_name)) COLLATE utf8mb4_bin
      HAVING COUNT(*) > 1
  )
ORDER BY normalized_scientific_name, id;

SELECT
    d.id,
    d.common_name,
    d.scientific_name,
    LOWER(TRIM(d.scientific_name)) COLLATE utf8mb4_bin AS normalized_scientific_name
FROM extinct_animals d
WHERE d.scientific_name IS NOT NULL AND TRIM(d.scientific_name) <> ''
  AND LOWER(TRIM(d.scientific_name)) COLLATE utf8mb4_bin IN (
      SELECT LOWER(TRIM(scientific_name)) COLLATE utf8mb4_bin
      FROM extinct_animals
      WHERE scientific_name IS NOT NULL AND TRIM(scientific_name) <> ''
      GROUP BY LOWER(TRIM(scientific_name)) COLLATE utf8mb4_bin
      HAVING COUNT(*) > 1
  )
ORDER BY normalized_scientific_name, id;

ALTER TABLE animals
    ADD COLUMN IF NOT EXISTS `scientific_name_normalized` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin GENERATED ALWAYS AS (NULLIF(LOWER(TRIM(`scientific_name`)), '')) PERSISTENT,
    ADD UNIQUE INDEX IF NOT EXISTS `uq_animals_scientific_name_normalized` (`scientific_name_normalized`);

ALTER TABLE extinct_animals
    ADD COLUMN IF NOT EXISTS `scientific_name_normalized` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin GENERATED ALWAYS AS (NULLIF(LOWER(TRIM(`scientific_name`)), '')) PERSISTENT,
    ADD UNIQUE INDEX IF NOT EXISTS `uq_extinct_animals_scientific_name_normalized` (`scientific_name_normalized`);