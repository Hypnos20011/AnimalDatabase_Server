-- Run locally first. On the live database, apply only after a backup and explicit approval.
-- Creates dinosaur storage only. Does not read or change animal tables.
CREATE TABLE IF NOT EXISTS `dinosaurs`
(
    `id` int(11) NOT NULL AUTO_INCREMENT,
    `common_name` varchar(120) NOT NULL,
    `scientific_name` varchar(150) DEFAULT NULL,
    `name_meaning` varchar(200) DEFAULT NULL,
    `clade` varchar(80) DEFAULT NULL,
    `family` varchar(120) DEFAULT NULL,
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
    KEY `idx_dinosaurs_status` (`status`),
    KEY `idx_dinosaurs_period` (`period`),
    KEY `idx_dinosaurs_diet` (`diet`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `dinosaur_images`
(
    `id` int(11) NOT NULL AUTO_INCREMENT,
    `dinosaur_id` int(11) NOT NULL,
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
    KEY `idx_dinosaur_images_dinosaur` (`dinosaur_id`),
    CONSTRAINT `dinosaur_images_ibfk_1` FOREIGN KEY (`dinosaur_id`) REFERENCES `dinosaurs` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `dinosaur_fossil_areas`
(
    `dinosaur_id` int(11) NOT NULL,
    `area` varchar(30) NOT NULL,
    `sort_order` tinyint unsigned NOT NULL DEFAULT 0,
    PRIMARY KEY (`dinosaur_id`, `area`),
    KEY `idx_dinosaur_fossil_areas_area` (`area`),
    CONSTRAINT `dinosaur_fossil_areas_ibfk_1` FOREIGN KEY (`dinosaur_id`) REFERENCES `dinosaurs` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `dinosaur_fact_sources`
(
    `dinosaur_id` int(11) NOT NULL,
    `fact` varchar(20) NOT NULL,
    `source_kind` varchar(20) NOT NULL,
    `dataset_key` varchar(20) DEFAULT NULL,
    `label` varchar(200) DEFAULT NULL,
    `source_url` varchar(500) DEFAULT NULL,
    `detail` varchar(100) DEFAULT NULL,
    `updated_at` timestamp NOT NULL DEFAULT current_timestamp() ON UPDATE current_timestamp(),
    PRIMARY KEY (`dinosaur_id`, `fact`),
    CONSTRAINT `dinosaur_fact_sources_ibfk_1` FOREIGN KEY (`dinosaur_id`) REFERENCES `dinosaurs` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;
