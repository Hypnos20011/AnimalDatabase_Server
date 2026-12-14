# Release notes

## TraitDatasetImporter 1.0.0

- Adds a standalone offline importer for AnAge, COMBINE, AVONET, AmphiBIO, ReptTraits, FishBase, and SeaLifeBase.
- Uses ExcelDataReader 3.9.0 (MIT) for XLSX input and Parquet.Net 6.1.0 (MIT) for Parquet input.
- Generates reviewable SQL and a per-dataset JSON report; the importer has no API startup or database connection dependency.