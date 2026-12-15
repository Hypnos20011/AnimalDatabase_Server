-- Idempotent source-backed fact, image, and fossil-area updates for the seeded dinosaur species.
START TRANSACTION;

UPDATE `extinct_animals`
SET
    `name_meaning` = 'tyrant lizard king',
    `clade` = 'Theropoda',
    `family` = 'Tyrannosauridae',
    `animal_group` = 'dinosaur',
    `period` = 'Cretaceous',
    `period_stage` = 'Late Cretaceous (Campanian-Maastrichtian)',
    `lived_mya_min` = 66.00,
    `lived_mya_max` = 83.60,
    `diet` = 'carnivore',
    `locomotion` = 'bipedal',
    `length_mm_min` = 12300.00,
    `length_mm_max` = 13000.00,
    `height_mm_min` = 3660.00,
    `height_mm_max` = 3960.00,
    `weight_grams_min` = 5400000.000,
    `weight_grams_max` = 9220000.000,
    `fossil_region` = 'western North America',
    `discovered_year` = 1902,
    `named_by` = 'Henry Fairfield Osborn',
    `unknown_facts` = JSON_ARRAY('wingspan'),
    `profile` = 'Tyrannosaurus rex was a large bipedal theropod carnivore from western North America. PBDB occurrence records span Campanian to Maastrichtian formation ages, while the commonly cited fossil range is Late Maastrichtian (about 69.4 to 66 million years ago). Body-size estimates vary by specimen and method.\n\nDid you know: the name Tyrannosaurus rex means tyrant lizard king.',
    `source_url` = 'https://en.wikipedia.org/wiki/Tyrannosaurus'
WHERE `scientific_name` = 'Tyrannosaurus rex';

UPDATE `extinct_animals`
SET
    `name_meaning` = 'three-horned face',
    `clade` = 'Ceratopsia',
    `family` = 'Ceratopsidae',
    `animal_group` = 'dinosaur',
    `period` = 'Cretaceous',
    `period_stage` = 'Late Cretaceous (Campanian-Maastrichtian)',
    `lived_mya_min` = 66.00,
    `lived_mya_max` = 83.60,
    `diet` = 'herbivore',
    `locomotion` = 'quadrupedal',
    `length_mm_min` = 6700.00,
    `length_mm_max` = 8000.00,
    `height_mm_min` = 2300.00,
    `height_mm_max` = 3000.00,
    `weight_grams_min` = 5400000.000,
    `weight_grams_max` = 10000000.000,
    `fossil_region` = 'western North America',
    `discovered_year` = 1888,
    `named_by` = 'Othniel Charles Marsh',
    `unknown_facts` = JSON_ARRAY('wingspan'),
    `profile` = 'Triceratops horridus was a large, quadrupedal herbivore from western North America. PBDB occurrence records span Campanian to Maastrichtian formation ages, while its best-known fossils are Maastrichtian. Published body-size estimates vary across specimens.\n\nDid you know: the largest-known Triceratops skull is estimated to have been about 2.5 m long.',
    `source_url` = 'https://en.wikipedia.org/wiki/Triceratops'
WHERE `scientific_name` = 'Triceratops horridus';

UPDATE `extinct_animals`
SET
    `name_meaning` = 'roof lizard',
    `clade` = 'Stegosauria',
    `family` = 'Stegosauridae',
    `animal_group` = 'dinosaur',
    `period` = 'Jurassic',
    `period_stage` = 'Late Jurassic (Kimmeridgian-Tithonian)',
    `lived_mya_min` = 143.10,
    `lived_mya_max` = 154.80,
    `diet` = 'herbivore',
    `locomotion` = 'quadrupedal',
    `length_mm_min` = 6500.00,
    `length_mm_max` = 6500.00,
    `height_mm_min` = 2000.00,
    `height_mm_max` = 2000.00,
    `weight_grams_min` = 3500000.000,
    `weight_grams_max` = 3500000.000,
    `fossil_region` = 'western North America',
    `discovered_year` = 1886,
    `named_by` = 'Othniel Charles Marsh',
    `unknown_facts` = JSON_ARRAY('wingspan'),
    `profile` = 'Stegosaurus stenops was a quadrupedal herbivore from the Late Jurassic Morrison Formation of western North America. PBDB occurrence records span Kimmeridgian to Tithonian formation ages. One subadult specimen is about 2 m tall; a reliable adult height estimate is not established.\n\nDid you know: its name means roof lizard, and its plates formed two staggered rows.',
    `source_url` = 'https://en.wikipedia.org/wiki/Stegosaurus'
WHERE `scientific_name` = 'Stegosaurus stenops';

INSERT INTO `extinct_animal_fossil_areas` (`extinct_animal_id`, `area`, `sort_order`)
SELECT d.`id`, 'north america', 0
FROM `extinct_animals` d
WHERE d.`scientific_name` IN ('Tyrannosaurus rex', 'Triceratops horridus', 'Stegosaurus stenops')
  AND NOT EXISTS (
      SELECT 1 FROM `extinct_animal_fossil_areas` areas
      WHERE areas.`extinct_animal_id` = d.`id` AND areas.`area` = 'north america'
  );

DELETE existing
FROM `extinct_animal_images` existing
JOIN `extinct_animals` dinosaur ON dinosaur.`id` = existing.`extinct_animal_id`
WHERE dinosaur.`scientific_name` = 'Stegosaurus stenops'
  AND existing.`url` NOT IN (
      'https://upload.wikimedia.org/wikipedia/commons/e/e1/Stegosaurus_Skeleton.jpg',
      'https://upload.wikimedia.org/wikipedia/commons/d/d8/Stegosaurus_stenops_Life_Reconstruction.png'
  );

INSERT INTO `extinct_animal_images` (
    `extinct_animal_id`, `kind`, `url`, `caption`, `attribution`, `source_page_url`, `license_name`, `license_url`,
    `openverse_id`, `focus_x`, `focus_y`, `sort_order`
)
SELECT d.`id`, photos.`kind`, photos.`url`, photos.`caption`, photos.`attribution`, photos.`source_page_url`,
       photos.`license_name`, photos.`license_url`, NULL, NULL, NULL, photos.`sort_order`
FROM `extinct_animals` d
JOIN (
    SELECT 'Tyrannosaurus rex' AS `scientific_name`, 'unspecified' AS `kind`,
           'https://upload.wikimedia.org/wikipedia/commons/1/1e/Field_fg05.jpg' AS `url`,
           'Sue, mounted skeleton at the Field Museum' AS `caption`, 'Fritz Geller-Grimm' AS `attribution`,
           'https://commons.wikimedia.org/wiki/File:Field_fg05.jpg' AS `source_page_url`,
           'CC BY-SA 2.5' AS `license_name`, 'https://creativecommons.org/licenses/by-sa/2.5' AS `license_url`,
           0 AS `sort_order`
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'unspecified',
           'https://upload.wikimedia.org/wikipedia/commons/b/b4/T-Rex.jpg',
           'Mounted Tyrannosaurus skeleton at the American Museum of Natural History', 'J.M. Luijt',
           'https://commons.wikimedia.org/wiki/File:T-Rex.jpg', 'CC BY-SA 2.5 NL',
           'https://creativecommons.org/licenses/by-sa/2.5/nl/deed.en', 1
    UNION ALL
    SELECT 'Triceratops horridus', 'unspecified',
           'https://upload.wikimedia.org/wikipedia/commons/1/12/LA-Triceratops_mount-1.jpg',
           'Mounted Triceratops skeleton', 'Allie_Caulfield; processed by MathKnight',
           'https://commons.wikimedia.org/wiki/File:LA-Triceratops_mount-1.jpg', 'CC BY-SA 3.0',
           'https://creativecommons.org/licenses/by-sa/3.0', 0
    UNION ALL
    SELECT 'Triceratops horridus', 'unspecified',
           'https://upload.wikimedia.org/wikipedia/commons/4/4d/Triceratops_side_view.jpg',
           'Side view of a mounted Triceratops skeleton', 'Quadell',
           'https://commons.wikimedia.org/wiki/File:Triceratops_side_view.jpg', 'CC BY-SA 2.0 Generic',
           'https://creativecommons.org/licenses/by-sa/2.0/', 1
    UNION ALL
    SELECT 'Stegosaurus stenops', 'unspecified',
           'https://upload.wikimedia.org/wikipedia/commons/e/e1/Stegosaurus_Skeleton.jpg',
           'Mounted Stegosaurus skeleton', 'Motokoka',
           'https://commons.wikimedia.org/wiki/File:Stegosaurus_Skeleton.jpg', 'CC BY-SA 4.0',
           'https://creativecommons.org/licenses/by-sa/4.0', 0
    UNION ALL
    SELECT 'Stegosaurus stenops', 'unspecified',
           'https://upload.wikimedia.org/wikipedia/commons/d/d8/Stegosaurus_stenops_Life_Reconstruction.png',
           'Life reconstruction of Stegosaurus stenops', 'Fred Wierum',
           'https://commons.wikimedia.org/wiki/File:Stegosaurus_stenops_Life_Reconstruction.png', 'CC BY-SA 4.0',
           'https://creativecommons.org/licenses/by-sa/4.0', 1
) AS photos ON photos.`scientific_name` = d.`scientific_name`
WHERE NOT EXISTS (
    SELECT 1 FROM `extinct_animal_images` existing
    WHERE existing.`extinct_animal_id` = d.`id` AND existing.`url` = photos.`url`
);

INSERT INTO `extinct_animal_fact_sources` (
    `extinct_animal_id`, `fact`, `source_kind`, `dataset_key`, `label`, `source_url`, `detail`
)
SELECT d.`id`, sources.`fact`, sources.`source_kind`, NULL, sources.`label`, sources.`source_url`, sources.`detail`
FROM `extinct_animals` d
JOIN (
    SELECT 'Tyrannosaurus rex' AS `scientific_name`, 'length' AS `fact`, 'wikipedia' AS `source_kind`,
           'Body length' AS `label`, 'https://en.wikipedia.org/wiki/Tyrannosaurus' AS `source_url`,
           'Sue 12.3-12.8 m; Scotty is reported at about 13 m.' AS `detail`
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'height', 'wikipedia', 'Hip height',
           'https://en.wikipedia.org/wiki/Tyrannosaurus', 'Sue estimated at 3.66-3.96 m at the hips.'
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'weight', 'wikipedia', 'Body mass',
           'https://en.wikipedia.org/wiki/Tyrannosaurus',
           'Common estimates 5.4-8.0 t; maximum-Sue estimates 8.4-9.22 t.'
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'lived', 'manual', 'Lived',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Tyrannosaurus%20rex&show=loc,strat&limit=all',
           'PBDB: 83.6-66 Ma formation envelope; commonly cited 69.4-66 Ma is narrower.'
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'diet', 'wikipedia', 'Diet',
           'https://en.wikipedia.org/wiki/Tyrannosaurus', 'Bipedal carnivorous theropod.'
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'period', 'wikipedia', 'Period and stage',
           'https://en.wikipedia.org/wiki/Tyrannosaurus', 'Late Cretaceous; commonly dated to Late Maastrichtian.'
    UNION ALL
    SELECT 'Tyrannosaurus rex', 'range', 'manual', 'Fossil range',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Tyrannosaurus%20rex&show=loc,strat&limit=all',
           'US, Canada and Mexico; formations include Hell Creek, Lance and Scollard.'
    UNION ALL
    SELECT 'Triceratops horridus', 'length', 'wikipedia', 'Body length',
           'https://en.wikipedia.org/wiki/Triceratops', 'Kelsey 6.7-7.3 m; Big John estimated at 8.0 m.'
    UNION ALL
    SELECT 'Triceratops horridus', 'height', 'wikipedia', 'Height',
           'https://en.wikipedia.org/wiki/Triceratops', 'Kelsey about 2.3 m; Big John about 3.0 m.'
    UNION ALL
    SELECT 'Triceratops horridus', 'weight', 'wikipedia', 'Body mass',
           'https://en.wikipedia.org/wiki/Triceratops', 'Kelsey about 5.4 t; broader adult estimates reach 10 t.'
    UNION ALL
    SELECT 'Triceratops horridus', 'lived', 'manual', 'Lived',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Triceratops%20horridus&show=loc,strat&limit=all',
           'PBDB: 83.6-66 Ma formation envelope; best-known records are Maastrichtian.'
    UNION ALL
    SELECT 'Triceratops horridus', 'diet', 'wikipedia', 'Diet',
           'https://en.wikipedia.org/wiki/Triceratops', 'Herbivorous ceratopsian.'
    UNION ALL
    SELECT 'Triceratops horridus', 'period', 'wikipedia', 'Period and stage',
           'https://en.wikipedia.org/wiki/Triceratops', 'Late Cretaceous; best-known records are Maastrichtian.'
    UNION ALL
    SELECT 'Triceratops horridus', 'range', 'manual', 'Fossil range',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Triceratops%20horridus&show=loc,strat&limit=all',
           'US and Canada; formations include Hell Creek, Lance and Scollard.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'length', 'wikipedia', 'Body length',
           'https://en.wikipedia.org/wiki/Stegosaurus', 'S. stenops length estimate is 6.5 m.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'height', 'manual', 'Height',
           'https://doi.org/10.1098/rsbl.2014.0984',
           'A subadult specimen is about 2 m tall; adult height remains uncertain.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'weight', 'wikipedia', 'Body mass',
           'https://en.wikipedia.org/wiki/Stegosaurus', 'S. stenops body-mass estimate is 3.5 t.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'lived', 'manual', 'Lived',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Stegosaurus%20stenops&show=loc,strat&limit=all',
           'PBDB: 154.8-143.1 Ma collection envelope; formation-wide dates are coarse.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'diet', 'wikipedia', 'Diet',
           'https://en.wikipedia.org/wiki/Stegosaurus', 'Quadrupedal herbivore.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'period', 'wikipedia', 'Period and stage',
           'https://en.wikipedia.org/wiki/Stegosaurus', 'Late Jurassic; fossils occur in the Morrison Formation.'
    UNION ALL
    SELECT 'Stegosaurus stenops', 'range', 'manual', 'Fossil range',
           'https://paleobiodb.org/data1.2/occs/list.json?base_name=Stegosaurus%20stenops&show=loc,strat&limit=all',
           'Colorado, Utah and Wyoming, US; Morrison Formation.'
) AS sources ON sources.`scientific_name` = d.`scientific_name`
ON DUPLICATE KEY UPDATE
    `source_kind` = VALUES(`source_kind`),
    `label` = VALUES(`label`),
    `source_url` = VALUES(`source_url`),
    `detail` = VALUES(`detail`);

COMMIT;