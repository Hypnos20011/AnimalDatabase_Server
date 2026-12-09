CREATE TABLE IF NOT EXISTS `animal_range_areas`
(
    `animal_id` int(11) NOT NULL,
    `area` varchar(30) NOT NULL,
    `sort_order` tinyint unsigned NOT NULL DEFAULT 0,

    PRIMARY KEY (`animal_id`, `area`),
    INDEX `idx_animal_range_areas_area` (`area`),
    CONSTRAINT FOREIGN KEY (`animal_id`) REFERENCES `animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

CREATE TABLE IF NOT EXISTS `animal_range_countries`
(
    `animal_id` int(11) NOT NULL,
    `country_code` char(2) NOT NULL,
    `sort_order` tinyint unsigned NOT NULL DEFAULT 0,

    PRIMARY KEY (`animal_id`, `country_code`),
    INDEX `idx_animal_range_countries_country_code` (`country_code`),
    CONSTRAINT FOREIGN KEY (`animal_id`) REFERENCES `animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;