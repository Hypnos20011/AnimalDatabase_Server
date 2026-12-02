CREATE TABLE IF NOT EXISTS `animal_habitat_types`
(
    `animal_id` int(11) NOT NULL,
    `habitat_type` varchar(30) NOT NULL,
    `sort_order` tinyint unsigned NOT NULL DEFAULT 0,

    PRIMARY KEY (`animal_id`, `habitat_type`),
    INDEX `idx_animal_habitat_types_habitat_type` (`habitat_type`),
    CONSTRAINT FOREIGN KEY (`animal_id`) REFERENCES `animals` (`id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

INSERT IGNORE INTO animal_habitat_types (animal_id, habitat_type, sort_order)
SELECT id, habitat_type, 0
FROM animals
WHERE habitat_type IS NOT NULL AND habitat_type <> '';