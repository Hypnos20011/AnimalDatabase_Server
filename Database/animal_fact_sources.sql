CREATE TABLE IF NOT EXISTS `animal_fact_sources`
(
    `animal_id` int(11) NOT NULL,
    `fact` varchar(20) NOT NULL,
    `source_kind` varchar(20) NOT NULL,
    `dataset_key` varchar(20) DEFAULT NULL,
    `label` varchar(200) DEFAULT NULL,
    `source_url` varchar(500) DEFAULT NULL,
    `detail` varchar(100) DEFAULT NULL,
    `updated_at` timestamp NOT NULL DEFAULT current_timestamp() ON UPDATE current_timestamp(),

    PRIMARY KEY (`animal_id`, `fact`),
    CONSTRAINT FOREIGN KEY (`animal_id`) REFERENCES `animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;