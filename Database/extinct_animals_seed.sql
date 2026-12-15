-- Idempotent seed for three genus pages on English Wikipedia.
-- Size, wingspan, height, weight and lived-mya columns stay NULL: those figures were not copied.
INSERT INTO `extinct_animals` (
    `common_name`, `scientific_name`, `name_meaning`, `clade`, `family`, `animal_group`, `period`, `period_stage`,
    `diet`, `locomotion`, `fossil_region`, `discovered_year`, `named_by`, `profile`, `source_url`,
    `status`, `submitted_by`
)
SELECT
    'Tyrannosaurus rex',
    'Tyrannosaurus rex',
    'tyrant lizard king',
    'Theropoda',
    'Tyrannosauridae',
    'dinosaur',
    'Cretaceous',
    'Late Cretaceous',
    'carnivore',
    'bipedal',
    'western North America',
    1902,
    'Henry Fairfield Osborn',
    'Tyrannosaurus is a genus of large theropod dinosaur. Tyrannosaurus rex lived in what is now western North America during the Late Cretaceous and is known from Maastrichtian rocks.\n\nFun fact: Henry Fairfield Osborn named it in 1905. The genus name joins the Greek words for tyrant and lizard, and rex is Latin for king.',
    'https://en.wikipedia.org/wiki/Tyrannosaurus',
    'approved',
    'admin'
WHERE NOT EXISTS (
    SELECT 1 FROM `extinct_animals` WHERE `scientific_name` = 'Tyrannosaurus rex'
);

INSERT INTO `extinct_animal_fossil_areas` (`extinct_animal_id`, `area`, `sort_order`)
SELECT d.`id`, 'north america', 0
FROM `extinct_animals` d
WHERE d.`scientific_name` = 'Tyrannosaurus rex'
  AND NOT EXISTS (
      SELECT 1 FROM `extinct_animal_fossil_areas` areas
      WHERE areas.`extinct_animal_id` = d.`id` AND areas.`area` = 'north america'
  );

INSERT INTO `extinct_animals` (
    `common_name`, `scientific_name`, `name_meaning`, `clade`, `family`, `animal_group`, `period`, `period_stage`,
    `diet`, `locomotion`, `fossil_region`, `discovered_year`, `named_by`, `profile`, `source_url`,
    `status`, `submitted_by`
)
SELECT
    'Triceratops horridus',
    'Triceratops horridus',
    'three-horned face',
    'Ceratopsia',
    'Ceratopsidae',
    'dinosaur',
    'Cretaceous',
    'Late Cretaceous (Maastrichtian)',
    'herbivore',
    'quadrupedal',
    'western North America',
    NULL,
    'Othniel Charles Marsh',
    'Triceratops is a genus of ceratopsian dinosaur. Triceratops horridus was a plant-eating quadruped from the Late Cretaceous of western North America.\n\nFun fact: The name means three-horned face. Othniel Charles Marsh named the genus in 1889.',
    'https://en.wikipedia.org/wiki/Triceratops',
    'approved',
    'admin'
WHERE NOT EXISTS (
    SELECT 1 FROM `extinct_animals` WHERE `scientific_name` = 'Triceratops horridus'
);

INSERT INTO `extinct_animal_fossil_areas` (`extinct_animal_id`, `area`, `sort_order`)
SELECT d.`id`, 'north america', 0
FROM `extinct_animals` d
WHERE d.`scientific_name` = 'Triceratops horridus'
  AND NOT EXISTS (
      SELECT 1 FROM `extinct_animal_fossil_areas` areas
      WHERE areas.`extinct_animal_id` = d.`id` AND areas.`area` = 'north america'
  );

INSERT INTO `extinct_animals` (
    `common_name`, `scientific_name`, `name_meaning`, `clade`, `family`, `animal_group`, `period`, `period_stage`,
    `diet`, `locomotion`, `fossil_region`, `discovered_year`, `named_by`, `profile`, `source_url`,
    `status`, `submitted_by`
)
SELECT
    'Stegosaurus stenops',
    'Stegosaurus stenops',
    'roof lizard',
    'Stegosauria',
    'Stegosauridae',
    'dinosaur',
    'Jurassic',
    'Late Jurassic',
    'herbivore',
    'quadrupedal',
    'western North America',
    NULL,
    'Othniel Charles Marsh',
    'Stegosaurus is a genus of stegosaurid dinosaur from the Late Jurassic of western North America. Stegosaurus stenops walked on four legs and ate plants.\n\nFun fact: Othniel Charles Marsh named Stegosaurus in 1877. The name means roof lizard.',
    'https://en.wikipedia.org/wiki/Stegosaurus',
    'approved',
    'admin'
WHERE NOT EXISTS (
    SELECT 1 FROM `extinct_animals` WHERE `scientific_name` = 'Stegosaurus stenops'
);

INSERT INTO `extinct_animal_fossil_areas` (`extinct_animal_id`, `area`, `sort_order`)
SELECT d.`id`, 'north america', 0
FROM `extinct_animals` d
WHERE d.`scientific_name` = 'Stegosaurus stenops'
  AND NOT EXISTS (
      SELECT 1 FROM `extinct_animal_fossil_areas` areas
      WHERE areas.`extinct_animal_id` = d.`id` AND areas.`area` = 'north america'
  );
