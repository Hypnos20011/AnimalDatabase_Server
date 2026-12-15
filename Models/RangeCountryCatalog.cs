using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Models;

public sealed record RangeCountry(string Code, string Name, string Continent, IReadOnlyList<string> Aliases);

public static class RangeCountryCatalog
{
    private const string Entries = """
                                   AD|Andorra|europe|
                                   AE|United Arab Emirates|asia|UAE
                                   AF|Afghanistan|asia|
                                   AG|Antigua and Barbuda|north america|
                                   AI|Anguilla|north america|
                                   AL|Albania|europe|
                                   AM|Armenia|asia|
                                   AO|Angola|africa|
                                   AQ|Antarctica|antarctica|
                                   AR|Argentina|south america|
                                   AS|American Samoa|oceania|
                                   AT|Austria|europe|
                                   AU|Australia|oceania|
                                   AW|Aruba|north america|
                                   AX|Åland Islands|europe|Aland Islands
                                   AZ|Azerbaijan|asia|
                                   BA|Bosnia and Herzegovina|europe|
                                   BB|Barbados|north america|
                                   BD|Bangladesh|asia|
                                   BE|Belgium|europe|
                                   BF|Burkina Faso|africa|
                                   BG|Bulgaria|europe|
                                   BH|Bahrain|asia|
                                   BI|Burundi|africa|
                                   BJ|Benin|africa|
                                   BL|Saint Barthélemy|north america|St. Barthélemy;Saint Barthelemy;St. Barthelemy
                                   BM|Bermuda|north america|
                                   BN|Brunei|asia|Brunei Darussalam
                                   BO|Bolivia|south america|Bolivia (Plurinational State of)
                                   BQ|Caribbean Netherlands|north america|Bonaire;Sint Eustatius and Saba;Bonaire, Sint Eustatius and Saba
                                   BR|Brazil|south america|Brasil
                                   BS|Bahamas|north america|The Bahamas
                                   BT|Bhutan|asia|
                                   BV|Bouvet Island|antarctica|
                                   BW|Botswana|africa|
                                   BY|Belarus|europe|
                                   BZ|Belize|north america|
                                   CA|Canada|north america|
                                   CC|Cocos (Keeling) Islands|oceania|Cocos Islands;Keeling Islands
                                   CD|Democratic Republic of the Congo|africa|DR Congo;DRC;Congo-Kinshasa;Congo, Democratic Republic of the
                                   CF|Central African Republic|africa|
                                   CG|Republic of the Congo|africa|Congo Republic;Congo-Brazzaville
                                   CH|Switzerland|europe|Swiss Confederation
                                   CI|Côte d'Ivoire|africa|Cote d'Ivoire;Cote dIvoire;Ivory Coast
                                   CK|Cook Islands|oceania|
                                   CL|Chile|south america|
                                   CM|Cameroon|africa|
                                   CN|China|asia|People's Republic of China;PR China
                                   CO|Colombia|south america|
                                   CR|Costa Rica|north america|
                                   CU|Cuba|north america|
                                   CV|Cabo Verde|africa|Cape Verde
                                   CW|Curaçao|north america|Curacao
                                   CX|Christmas Island|oceania|
                                   CY|Cyprus|asia|
                                   CZ|Czechia|europe|Czech Republic
                                   DE|Germany|europe|
                                   DJ|Djibouti|africa|
                                   DK|Denmark|europe|
                                   DM|Dominica|north america|
                                   DO|Dominican Republic|north america|
                                   DZ|Algeria|africa|
                                   EC|Ecuador|south america|
                                   EE|Estonia|europe|
                                   EG|Egypt|africa|
                                   EH|Western Sahara|africa|
                                   ER|Eritrea|africa|
                                   ES|Spain|europe|
                                   ET|Ethiopia|africa|
                                   FI|Finland|europe|
                                   FJ|Fiji|oceania|
                                   FK|Falkland Islands|south america|Falkland Islands (Malvinas)
                                   FM|Micronesia|oceania|Federated States of Micronesia
                                   FO|Faroe Islands|europe|
                                   FR|France|europe|
                                   GA|Gabon|africa|
                                   GB|United Kingdom|europe|UK;Great Britain;Britain;United Kingdom of Great Britain and Northern Ireland
                                   GD|Grenada|north america|
                                   GE|Georgia|asia|
                                   GF|French Guiana|south america|
                                   GG|Guernsey|europe|
                                   GH|Ghana|africa|
                                   GI|Gibraltar|europe|
                                   GL|Greenland|north america|
                                   GM|Gambia|africa|The Gambia
                                   GN|Guinea|africa|
                                   GP|Guadeloupe|north america|
                                   GQ|Equatorial Guinea|africa|
                                   GR|Greece|europe|
                                   GS|South Georgia and the South Sandwich Islands|antarctica|
                                   GT|Guatemala|north america|
                                   GU|Guam|oceania|
                                   GW|Guinea-Bissau|africa|
                                   GY|Guyana|south america|
                                   HK|Hong Kong|asia|Hong Kong SAR
                                   HM|Heard Island and McDonald Islands|antarctica|
                                   HN|Honduras|north america|
                                   HR|Croatia|europe|
                                   HT|Haiti|north america|
                                   HU|Hungary|europe|
                                   ID|Indonesia|asia|
                                   IE|Ireland|europe|
                                   IL|Israel|asia|
                                   IM|Isle of Man|europe|
                                   IN|India|asia|
                                   IO|British Indian Ocean Territory|asia|Chagos Archipelago
                                   IQ|Iraq|asia|
                                   IR|Iran|asia|Iran (Islamic Republic of)
                                   IS|Iceland|europe|
                                   IT|Italy|europe|
                                   JE|Jersey|europe|
                                   JM|Jamaica|north america|
                                   JO|Jordan|asia|
                                   JP|Japan|asia|
                                   KE|Kenya|africa|
                                   KG|Kyrgyzstan|asia|
                                   KH|Cambodia|asia|
                                   KI|Kiribati|oceania|
                                   KM|Comoros|africa|
                                   KN|Saint Kitts and Nevis|north america|St. Kitts and Nevis
                                   KP|North Korea|asia|Democratic People's Republic of Korea;DPRK;Korea, Democratic People's Republic of
                                   KR|South Korea|asia|Republic of Korea;Korea, Republic of
                                   KW|Kuwait|asia|
                                   KY|Cayman Islands|north america|
                                   KZ|Kazakhstan|asia|
                                   LA|Laos|asia|Lao People's Democratic Republic
                                   LB|Lebanon|asia|
                                   LC|Saint Lucia|north america|St. Lucia
                                   LI|Liechtenstein|europe|
                                   LK|Sri Lanka|asia|
                                   LR|Liberia|africa|
                                   LS|Lesotho|africa|
                                   LT|Lithuania|europe|
                                   LU|Luxembourg|europe|
                                   LV|Latvia|europe|
                                   LY|Libya|africa|
                                   MA|Morocco|africa|
                                   MC|Monaco|europe|
                                   MD|Moldova|europe|Republic of Moldova
                                   ME|Montenegro|europe|
                                   MF|Saint Martin (French part)|north america|Saint Martin;St. Martin
                                   MG|Madagascar|africa|
                                   MH|Marshall Islands|oceania|
                                   MK|North Macedonia|europe|Macedonia;Macedonia, the former Yugoslav Republic of
                                   ML|Mali|africa|
                                   MM|Myanmar|asia|Burma
                                   MN|Mongolia|asia|
                                   MO|Macao|asia|Macau
                                   MP|Northern Mariana Islands|oceania|
                                   MQ|Martinique|north america|
                                   MR|Mauritania|africa|
                                   MS|Montserrat|north america|
                                   MT|Malta|europe|
                                   MU|Mauritius|africa|
                                   MV|Maldives|asia|
                                   MW|Malawi|africa|
                                   MX|Mexico|north america|México
                                   MY|Malaysia|asia|
                                   MZ|Mozambique|africa|
                                   NA|Namibia|africa|
                                   NC|New Caledonia|oceania|
                                   NE|Niger|africa|
                                   NF|Norfolk Island|oceania|
                                   NG|Nigeria|africa|
                                   NI|Nicaragua|north america|
                                   NL|Netherlands|europe|The Netherlands;Holland
                                   NO|Norway|europe|
                                   NP|Nepal|asia|
                                   NR|Nauru|oceania|
                                   NU|Niue|oceania|
                                   NZ|New Zealand|oceania|Aotearoa
                                   OM|Oman|asia|
                                   PA|Panama|north america|
                                   PE|Peru|south america|
                                   PF|French Polynesia|oceania|
                                   PG|Papua New Guinea|oceania|
                                   PH|Philippines|asia|The Philippines
                                   PK|Pakistan|asia|
                                   PL|Poland|europe|
                                   PM|Saint Pierre and Miquelon|north america|St. Pierre and Miquelon
                                   PN|Pitcairn Islands|oceania|Pitcairn
                                   PR|Puerto Rico|north america|
                                   PS|Palestine|asia|State of Palestine;Palestinian Territories
                                   PT|Portugal|europe|
                                   PW|Palau|oceania|
                                   PY|Paraguay|south america|
                                   QA|Qatar|asia|
                                   RE|Réunion|africa|Reunion
                                   RO|Romania|europe|
                                   RS|Serbia|europe|
                                   RU|Russia|europe|Russian Federation
                                   RW|Rwanda|africa|
                                   SA|Saudi Arabia|asia|
                                   SB|Solomon Islands|oceania|
                                   SC|Seychelles|africa|
                                   SD|Sudan|africa|
                                   SE|Sweden|europe|
                                   SG|Singapore|asia|
                                   SH|Saint Helena, Ascension and Tristan da Cunha|africa|Saint Helena;St. Helena
                                   SI|Slovenia|europe|
                                   SJ|Svalbard and Jan Mayen|europe|
                                   SK|Slovakia|europe|
                                   SL|Sierra Leone|africa|
                                   SM|San Marino|europe|
                                   SN|Senegal|africa|
                                   SO|Somalia|africa|
                                   SR|Suriname|south america|
                                   SS|South Sudan|africa|
                                   ST|Sao Tome and Principe|africa|São Tomé and Príncipe
                                   SV|El Salvador|north america|
                                   SX|Sint Maarten (Dutch part)|north america|Sint Maarten
                                   SY|Syria|asia|Syrian Arab Republic
                                   SZ|Eswatini|africa|Swaziland
                                   TC|Turks and Caicos Islands|north america|
                                   TD|Chad|africa|
                                   TF|French Southern Territories|antarctica|French Southern and Antarctic Lands
                                   TG|Togo|africa|
                                   TH|Thailand|asia|
                                   TJ|Tajikistan|asia|
                                   TK|Tokelau|oceania|
                                   TL|Timor-Leste|asia|East Timor
                                   TM|Turkmenistan|asia|
                                   TN|Tunisia|africa|
                                   TO|Tonga|oceania|
                                   TR|Turkey|asia|Türkiye
                                   TT|Trinidad and Tobago|north america|
                                   TV|Tuvalu|oceania|
                                   TW|Taiwan|asia|Taiwan, Province of China
                                   TZ|Tanzania|africa|United Republic of Tanzania
                                   UA|Ukraine|europe|
                                   UG|Uganda|africa|
                                   UM|United States Minor Outlying Islands|oceania|
                                   US|United States|north america|United States of America;USA;U.S.;America
                                   UY|Uruguay|south america|
                                   UZ|Uzbekistan|asia|
                                   VA|Vatican City|europe|Holy See
                                   VC|Saint Vincent and the Grenadines|north america|St. Vincent and the Grenadines
                                   VE|Venezuela|south america|Venezuela (Bolivarian Republic of)
                                   VG|British Virgin Islands|north america|Virgin Islands, British
                                   VI|U.S. Virgin Islands|north america|United States Virgin Islands;Virgin Islands, U.S.
                                   VN|Vietnam|asia|Viet Nam
                                   VU|Vanuatu|oceania|
                                   WF|Wallis and Futuna|oceania|
                                   WS|Samoa|oceania|Western Samoa
                                   YE|Yemen|asia|
                                   YT|Mayotte|africa|
                                   ZA|South Africa|africa|
                                   ZM|Zambia|africa|
                                   ZW|Zimbabwe|africa|
                                   """;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly IReadOnlyDictionary<string, RangeCountry> ByCode;
    private static readonly IReadOnlyDictionary<string, RangeCountry> ByName;

    static RangeCountryCatalog()
    {
        var countries = Entries.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|', 4))
            .Select(parts => new RangeCountry(parts[0], parts[1], parts[2],
                parts.Length < 4 || string.IsNullOrEmpty(parts[3])
                    ? []
                    : parts[3].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToArray();
        ByCode = countries.ToDictionary(country => country.Code, StringComparer.OrdinalIgnoreCase);
        ByName = countries.SelectMany(country => new[] { country.Name }.Concat(country.Aliases)
                .Select(name => (Key: NameKey(name), Country: country)))
            .GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Country, StringComparer.OrdinalIgnoreCase);
        Countries = Array.AsReadOnly(countries);
    }

    public static IReadOnlyList<RangeCountry> Countries { get; }

    public static bool TryGetByCode(string? code, out RangeCountry country)
    {
        country = null!;
        return code is not null && code.Length == 2 && ByCode.TryGetValue(code, out country!);
    }

    public static bool TryGetByName(string? name, out RangeCountry country)
    {
        country = null!;
        return !string.IsNullOrWhiteSpace(name) && ByName.TryGetValue(NameKey(name), out country!);
    }

    public static bool TryResolve(string? code, string? name, out RangeCountry country)
    {
        if (TryGetByCode(code, out country!))
        {
            return true;
        }

        return TryGetByName(name, out country!);
    }

    private static string NameKey(string name)
    {
        var normalized = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) is not UnicodeCategory.NonSpacingMark and
                not UnicodeCategory.SpacingCombiningMark and not UnicodeCategory.EnclosingMark)
            {
                builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
            }
        }

        return Whitespace.Replace(builder.ToString(), " ").Trim();
    }
}