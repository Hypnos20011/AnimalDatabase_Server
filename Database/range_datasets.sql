CREATE TABLE IF NOT EXISTS `range_dataset_countries`
(
    `dataset_key` varchar(20) NOT NULL,
    `name_key` varchar(255) NOT NULL,
    `country_name` varchar(100) NOT NULL,
    `country_code` char(2) DEFAULT NULL,

    PRIMARY KEY (`dataset_key`, `name_key`, `country_name`),
    INDEX `idx_range_dataset_name_key` (`name_key`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;