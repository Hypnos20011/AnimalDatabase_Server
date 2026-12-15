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

Range sources use the same offline importer. Keep these additional files in `--range-input-dir` (or in `--input-dir`):

| Dataset key | Expected files | Download |
|-------------|----------------|----------|
| `mdd` | `MDD_v2.5_6904species.csv` | [MDD v2.5 CSV](https://zenodo.org/api/records/21654811/files/MDD_v2.5_6904species.csv/content) |
| `fishbase_range` | `fishbase_country.parquet`, `fishbase_countref.parquet` | [country.parquet](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/fb/v26.06/parquet/country.parquet), [countref.parquet](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/fb/v26.06/parquet/countref.parquet) |
| `sealifebase_range` | `sealifebase_country.parquet`, `sealifebase_countref.parquet` | [country.parquet](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/slb/v26.06/parquet/country.parquet), [countref.parquet](https://s3.us-west-2.amazonaws.com/us-west-2.opendata.source.coop/cboettig/fishbase/slb/v26.06/parquet/countref.parquet) |

The FishBase and SeaLifeBase `species.parquet` files from the table above are also required; the importer looks for
`fishbase_species.parquet` and `sealifebase_species.parquet` in either input folder. Expected downloads are about
9.3 MB for MDD, 6.2 MB plus 0.3 MB for FishBase country/countref, and 3.7 MB plus 0.3 MB for SeaLifeBase
country/countref. Use the v26.06 snapshot, the newest available for this import. MDD rows with `extinct=1` or
`domestic=1` are skipped; country entries containing `?` are omitted. FishBase and SeaLifeBase rows require
`Status=Native` or `Endemic` and `CurrentPresence=Present`, ignoring case.

The MDD concept DOI `10.5281/zenodo.4139722` resolves to the current v2.5 record `10.5281/zenodo.21654811`, so this
import uses the v2.5 CSV and records that specific version. Source Cooperative identifies the FishBase and SeaLifeBase
snapshots as `CC BY-NC 4.0`; commercial use requires permission from the FishBase team. WoRMS distribution checks use
textual data under `CC BY 4.0`, with attribution to the WoRMS Editorial Board; redistribution of the complete WoRMS
database is not permitted ([WoRMS terms](https://www.marinespecies.org/about.php)). IUCN Red List terms prohibit
commercial use and reposting/redistribution of Red List data. Before making a site using IUCN suggestions public, review
the current [IUCN terms of use](https://www.iucnredlist.org/terms/terms-of-use) and obtain any required permission.

## Run

From the repository root, specify separate local input and output folders:

```powershell
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output
```

The optional `--only` argument accepts `anage`, `combine`, `avonet`, `amphibio`, `repttraits`, `fishbase`,
`sealifebase`, `mdd`, `fishbase_range`, or `sealifebase_range`. A missing input file is reported and skipped without
preventing the other datasets from being processed. Pass `--range-input-dir` when range files are kept separately;
otherwise `--input-dir` is searched too.
The optional `--animals-json` argument accepts a previously saved public `GET /api/animals` response; the importer never
calls the live server and uses the file only to report per-class dataset coverage.

To regenerate only the corrected AmphiBIO or SeaLifeBase rows, run one command for each dataset:

```powershell
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output --only amphibio
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --output-dir C:\data\trusted-traits\output --only sealifebase
```

Run all range imports together to produce one report, or select a single range dataset:

```powershell
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --range-input-dir C:\data\ranges\input --output-dir C:\data\ranges\output
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --range-input-dir C:\data\ranges\input --output-dir C:\data\ranges\output --only mdd
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --range-input-dir C:\data\ranges\input --output-dir C:\data\ranges\output --only fishbase_range
dotnet run --project tools\TraitDatasetImporter\TraitDatasetImporter.csproj -- --input-dir C:\data\trusted-traits\input --range-input-dir C:\data\ranges\input --output-dir C:\data\ranges\output --only sealifebase_range
```

The tool writes:

- `trusted_datasets_import.sql`: UTF-8 SQL with `SET NAMES utf8mb4`, a separate transaction for each available dataset,
  a dataset-specific delete, species inserts in batches of at most 500 rows, and an upsert of the dataset licence and
  attribution record. Re-running the same SQL file is idempotent.
- `trusted_datasets_report.json`: source file size and SHA-256, read/written/skipped counts and reasons, non-null trait
  counts, up to 10 sample rows, and optional per-class coverage from the supplied animals JSON.
- `range_mdd.sql`, `range_fishbase_range.sql`, and `range_sealifebase_range.sql`: one idempotent transaction per source,
  replacing only that source's `range_dataset_countries` rows and upserting its `trait_dataset` attribution. The
  `row_count` metadata value is the number of country rows written to `range_dataset_countries`.
- `range_datasets_import.sql`: the available range SQL files combined in dataset order.
- `range_datasets_report.json`: per-source input size and SHA-256, SQL size and SHA-256, rows read/written/skipped with
  reasons, species count, unresolved country-name count and up to 20 unresolved names, and optional animal coverage by
  class.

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

For range suggestions, take and verify a database backup, apply only `Database/range_datasets.sql`, then deploy the API.
After deployment, download the source files, run the range importer, and review `range_datasets_report.json` and each
per-dataset SQL file. Copy each reviewed SQL file with `scp`, verify its SHA-256 on both systems, then apply the files
one at a time with the UTF-8 connection character set; never paste generated SQL into a terminal:

```powershell
Get-FileHash C:\data\ranges\output\range_mdd.sql -Algorithm SHA256
```

```sh
sha256sum /tmp/range_mdd.sql
mariadb --default-character-set=utf8mb4 -u "$DB_USER" -p "$DB_NAME" < /tmp/range_mdd.sql
```

Repeat for `range_fishbase_range.sql` and `range_sealifebase_range.sql`. To roll back one imported range source, run
`DELETE FROM range_dataset_countries WHERE dataset_key = 'mdd';` and
`DELETE FROM trait_dataset WHERE dataset_key = 'mdd';` (replace `mdd` with the selected source key).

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