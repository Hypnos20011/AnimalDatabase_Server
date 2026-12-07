CREATE TABLE IF NOT EXISTS image_media (
  id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
  source_url VARCHAR(500) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
  status VARCHAR(10) NOT NULL DEFAULT 'pending',
  content_hash CHAR(32) NULL,
  width INT NULL,
  height INT NULL,
  variant_widths VARCHAR(40) NULL,
  bytes_total INT NULL,
  attempts INT NOT NULL DEFAULT 0,
  next_attempt_at TIMESTAMP NULL,
  last_error VARCHAR(500) NULL,
  created_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP,
  updated_at TIMESTAMP NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  UNIQUE KEY uq_image_media_source_url (source_url),
  KEY idx_image_media_status (status, next_attempt_at),
  KEY idx_image_media_content_hash (content_hash)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;