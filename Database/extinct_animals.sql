-- Run locally first. On the live database, apply only after a backup and explicit approval.
-- Creates extinct-animal storage only. Does not read or change animal tables.
CREATE TABLE IF NOT EXISTS `extinct_animals`
(
    `id` int(11) NOT NULL AUTO_INCREMENT,
    `common_name` varchar(120) NOT NULL,
    `scientific_name` varchar(150) DEFAULT NULL,
    `scientific_name_normalized` varchar(150) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin GENERATED ALWAYS AS (NULLIF(LOWER(TRIM(`scientific_name`)), '')) PERSISTENT,
    `name_meaning` varchar(200) DEFAULT NULL,
    `clade` varchar(80) DEFAULT NULL,
    `family` varchar(120) DEFAULT NULL,
    `animal_group` varchar(40) NOT NULL,
    `period` varchar(40) DEFAULT NULL,
    `period_stage` varchar(120) DEFAULT NULL,
    `lived_mya_min` decimal(7,2) DEFAULT NULL,
    `lived_mya_max` decimal(7,2) DEFAULT NULL,
    `diet` varchar(20) DEFAULT NULL,
    `locomotion` varchar(20) DEFAULT NULL,
    `length_mm_min` decimal(10,2) DEFAULT NULL,
    `length_mm_max` decimal(10,2) DEFAULT NULL,
    `height_mm_min` decimal(10,2) DEFAULT NULL,
    `height_mm_max` decimal(10,2) DEFAULT NULL,
    `weight_grams_min` decimal(14,3) DEFAULT NULL,
    `weight_grams_max` decimal(14,3) DEFAULT NULL,
    `wingspan_mm_min` decimal(10,2) DEFAULT NULL,
    `wingspan_mm_max` decimal(10,2) DEFAULT NULL,
    `fossil_region` varchar(255) DEFAULT NULL,
    `discovered_year` int(11) DEFAULT NULL,
    `extinct_year` int(11) DEFAULT NULL,
    `named_by` varchar(200) DEFAULT NULL,
    `unknown_facts` json DEFAULT NULL,
    `profile` text DEFAULT NULL,
    `source_url` varchar(500) DEFAULT NULL,
    `status` enum('pending','approved','rejected') NOT NULL DEFAULT 'approved',
    `submitted_by` enum('tester','admin') NOT NULL DEFAULT 'admin',
    `reviewed_at` timestamp NULL DEFAULT NULL,
    `review_note` varchar(500) DEFAULT NULL,
    `created_at` timestamp NOT NULL DEFAULT current_timestamp(),
    `updated_at` timestamp NOT NULL DEFAULT current_timestamp() ON UPDATE current_timestamp(),
    PRIMARY KEY (`id`),
    UNIQUE KEY `uq_extinct_animals_scientific_name_normalized` (`scientific_name_normalized`),
    KEY `idx_extinct_animals_status` (`status`),
    KEY `idx_extinct_animals_period` (`period`),
    KEY `idx_extinct_animals_diet` (`diet`),
    KEY `idx_extinct_animals_group` (`animal_group`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `extinct_animal_images`
(
    `id` int(11) NOT NULL AUTO_INCREMENT,
    `extinct_animal_id` int(11) NOT NULL,
    `kind` varchar(20) NOT NULL,
    `url` varchar(500) NOT NULL,
    `caption` varchar(200) DEFAULT NULL,
    `attribution` varchar(500) DEFAULT NULL,
    `source_page_url` varchar(500) DEFAULT NULL,
    `license_name` varchar(80) DEFAULT NULL,
    `license_url` varchar(500) DEFAULT NULL,
    `openverse_id` char(36) DEFAULT NULL,
    `focus_x` tinyint unsigned DEFAULT NULL,
    `focus_y` tinyint unsigned DEFAULT NULL,
    `sort_order` int(11) NOT NULL DEFAULT 0,
    `created_at` timestamp NOT NULL DEFAULT current_timestamp(),
    PRIMARY KEY (`id`),
    KEY `idx_extinct_animal_images_animal` (`extinct_animal_id`),
    CONSTRAINT `extinct_animal_images_ibfk_1` FOREIGN KEY (`extinct_animal_id`) REFERENCES `extinct_animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `extinct_animal_fossil_areas`
(
    `extinct_animal_id` int(11) NOT NULL,
    `area` varchar(30) NOT NULL,
    `sort_order` tinyint unsigned NOT NULL DEFAULT 0,
    PRIMARY KEY (`extinct_animal_id`, `area`),
    KEY `idx_extinct_animal_fossil_areas_area` (`area`),
    CONSTRAINT `extinct_animal_fossil_areas_ibfk_1` FOREIGN KEY (`extinct_animal_id`) REFERENCES `extinct_animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `extinct_animal_fact_sources`
(
    `extinct_animal_id` int(11) NOT NULL,
    `fact` varchar(20) NOT NULL,
    `source_kind` varchar(20) NOT NULL,
    `dataset_key` varchar(20) DEFAULT NULL,
    `label` varchar(200) DEFAULT NULL,
    `source_url` varchar(500) DEFAULT NULL,
    `detail` varchar(100) DEFAULT NULL,
    `updated_at` timestamp NOT NULL DEFAULT current_timestamp() ON UPDATE current_timestamp(),
    PRIMARY KEY (`extinct_animal_id`, `fact`),
    CONSTRAINT `extinct_animal_fact_sources_ibfk_1` FOREIGN KEY (`extinct_animal_id`) REFERENCES `extinct_animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;
