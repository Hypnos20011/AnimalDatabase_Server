CREATE TABLE IF NOT EXISTS `trait_dataset`
(
    `dataset_key` varchar(20) NOT NULL,
    `display_name` varchar(200) NOT NULL,
    `version_label` varchar(100) NOT NULL,
    `source_url` varchar(500) NOT NULL,
    `download_url` varchar(500) NOT NULL,
    `citation` text NOT NULL,
    `licence_name` varchar(200) NOT NULL,
    `licence_url` varchar(500) DEFAULT NULL,
    `licence_status` varchar(20) NOT NULL,
    `non_commercial_only` tinyint(1) NOT NULL DEFAULT 0,
    `file_sha256` char(64) NOT NULL,
    `row_count` int unsigned NOT NULL,
    `imported_at` timestamp NOT NULL,
    `notes` text DEFAULT NULL,

    PRIMARY KEY (`dataset_key`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `trait_dataset_species`
(
    `dataset_key` varchar(20) NOT NULL,
    `name_key` varchar(255) NOT NULL,
    `source_name` varchar(500) NOT NULL,
    `source_taxon_id` varchar(64) DEFAULT NULL,
    `length_mm` decimal(20,3) DEFAULT NULL,
    `length_kind` varchar(40) DEFAULT NULL,
    `mass_g` decimal(20,3) DEFAULT NULL,
    `mass_kind` varchar(20) DEFAULT NULL,
    `lifespan_months` decimal(12,1) DEFAULT NULL,
    `lifespan_origin` varchar(20) DEFAULT NULL,
    `activity_pattern` varchar(20) DEFAULT NULL,
    `data_quality` varchar(100) DEFAULT NULL,
    `sample_size` varchar(100) DEFAULT NULL,

    PRIMARY KEY (`dataset_key`, `name_key`),
    INDEX `idx_trait_dataset_species_name_key` (`name_key`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;