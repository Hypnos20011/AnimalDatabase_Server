CREATE TABLE IF NOT EXISTS searches
(
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    animal_id INT NULL,
    searched_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
    INDEX idx_searches_searched_at (searched_at),
    INDEX idx_searches_animal (animal_id),
    CONSTRAINT fk_searches_animal FOREIGN KEY (animal_id) REFERENCES animals (id) ON DELETE SET NULL
);