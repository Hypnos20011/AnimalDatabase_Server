SELECT id, common_name
FROM animals
WHERE iucn_status IS NULL
   OR iucn_status = ''
   OR iucn_status = 'unknown';