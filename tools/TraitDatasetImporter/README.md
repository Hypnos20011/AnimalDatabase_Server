# Trait dataset importer

This offline console tool converts local trusted-trait dataset files into reviewable SQL and a JSON report. It does not
connect to MariaDB, call the API, or require API keys or tokens. Keep downloaded input files and generated output outside
the repository; dataset files and generated SQL are not committed.

## Expected input files and downloads

Extract archives before running the importer. The `--input-dir` folder contains these exact file names:

| Dataset key | Expected file | Download |
|-------------|---------------|----------|
| `anage` | `anage_data.txt` | [AnAge dataset.zip](https://genomics.senescence.info/species/dataset.zip) |
| `combine` | `trait_data_reported.csv` | [COMBINE reported data](https://ndownloader.figshare.com/files/27703263) |
| `avonet` | `AVONET Supplementary dataset 1.xlsx` | [AVONET supplementary dataset 1](https://ndownloader.figshare.com/files/34480856) |
| `amphibio` | `AmphiBIO_v1.csv` | [AmphiBIO_v1.zip](https://ndownloader.figshare.com/files/8828578) |
| `repttraits` | `ReptTraits dataset v1-2.xlsx` | [ReptTraits dataset v1-2](https://ndownloader.figshare.com/files/45408133) |
| `fishbase` | `fishbase_species.parquet` | [FishBase species.parquet v26.06](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/fb/v26.06/parquet/species.parquet) |
| `sealifebase` | `sealifebase_species.parquet` | [SeaLifeBase species.parquet v26.06](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/slb/v26.06/parquet/species.parquet) |

The FishBase and SeaLifeBase downloads are both named `species.parquet`; rename each file to its expected name after
downloading. The AnAge, AmphiBIO, and other archives are processed from their extracted input files, not from the
archives themselves. These are local, offline importer inputs only; no reference text files are copied to or loaded by
the API.

## Run

From the repository root, specify separate local input and output folders:

```powershell
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output
```

The optional `--only` argument accepts one key: `anage`, `combine`, `avonet`, `amphibio`, `repttraits`, `fishbase`, or
`sealifebase`. A missing input file is reported and skipped without preventing the other datasets from being processed.
The optional `--animals-json` argument accepts a previously saved public `GET /api/animals` response; the importer never
calls the live server and uses the file only to report per-class dataset coverage.

To regenerate only the corrected AmphiBIO or SeaLifeBase rows, run one command for each dataset:

```powershell
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output --only amphibio
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output --only sealifebase
```

The tool writes:

- `trusted_datasets_import.sql`: UTF-8 SQL with `SET NAMES utf8mb4`, a separate transaction for each available dataset,
  a dataset-specific delete, species inserts in batches of at most 500 rows, and an upsert of the dataset licence and
  attribution record. Re-running the same SQL file is idempotent.
- `trusted_datasets_report.json`: source file size and SHA-256, read/written/skipped counts and reasons, non-null trait
  counts, up to 10 sample rows, and optional per-class coverage from the supplied animals JSON.

CSV and TSV readers process rows as a stream. XLSX files are read with ExcelDataReader 3.9.0, and Parquet row groups are
read with Parquet.Net 6.1.0; only each current row group, a 500-row SQL batch, and name keys needed for duplicate and
optional animal matching are retained. ExcelDataReader 3.9.0 and Parquet.Net 6.1.0 are both MIT-licensed. The API project
receives no package additions. See `RELEASE_NOTES.md` for the importer version and package references.

## Apply the output

The SQL is a manual operation. First take and verify a database backup. The 44a migration `Database/trusted_datasets.sql`
must have created `trait_dataset` and `trait_dataset_species`; after a backup, apply
`Database/animal_fact_sources.sql` before deploying the API branch. This API reads matching species rows by indexed
name key and continues without trusted values if those tables are empty. Download and extract source files locally,
run the importer with `--only amphibio` and `--only sealifebase` as needed, and review each report and generated SQL
including licence status and skipped rows before applying it manually.

Copy the reviewed SQL file to the server with `scp`, then verify the local and copied hashes match before execution:

```powershell
Get-FileHash C:\data\trusted-traits\output\trusted_datasets_import.sql -Algorithm SHA256
```

```sh
sha256sum /tmp/trusted_datasets_import.sql
```

After confirming the hashes, run the SQL using a file redirect and the UTF-8 connection character set, for example from
the server with the configured database credentials:

```sh
mariadb --default-character-set=utf8mb4 -u "$DB_USER" -p "$DB_NAME" < /tmp/trusted_datasets_import.sql
```

Never paste the generated SQL into a terminal. The importer does not read, print, or store database connection strings,
admin keys, tester keys, IUCN tokens, or Anthropic keys.

To roll back one dataset after import, delete its species rows and licence record:

```sql
DELETE FROM trait_dataset_species WHERE dataset_key = 'anage';
DELETE FROM trait_dataset WHERE dataset_key = 'anage';
```

## Verify after import

Check row counts by dataset and inspect several normalized-name matches:

```sql
SELECT dataset_key, COUNT(*) FROM trait_dataset_species GROUP BY dataset_key;
SELECT dataset_key, name_key, source_name, length_mm, mass_g, lifespan_months
FROM trait_dataset_species
WHERE name_key IN ('panthera leo', 'pica pica', 'rana temporaria')
ORDER BY name_key, dataset_key;
```

AnAge is available under HAGR's terms for all purposes, including commercial use, provided it is acknowledged in
presentations and publications; its generated record links to those terms and includes the required HAGR citation.
FishBase and SeaLifeBase are CC BY-NC 4.0 and are not licensed for commercial use. Commercial use requires permission
from the FishBase team. Figshare licence fields remain marked `unverified` because the official Figshare API metadata
had blank licence fields; secondary reports of CC BY 4.0 need confirmation before applying the generated SQL. The
AmphiBIO task-supplied Ecological Indicators DOI resolves to an unrelated article, so the generated citation uses the
verified Scientific Data paper and dataset DOI instead.