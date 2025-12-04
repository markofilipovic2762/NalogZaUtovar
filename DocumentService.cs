using Microsoft.AspNetCore.Http.HttpResults;
using Oracle.ManagedDataAccess.Client;
using Serilog;
using System.Data;

namespace NalogZaUtovar;

public class DocumentService
{
    private readonly string _connectionString;

    public DocumentService(string connectionString)
    {
        _connectionString = connectionString;
    }

    // ---------------------------------------------------------------
    // 1) Preuzimanje PDF-a po svim parametrima
    // ---------------------------------------------------------------
    public async Task<byte[]?> GetDocumentByDetailsAsync(string skladiste, string kupac, string kamion, int nalog)
    {
        const string query = @"
            SELECT DOKUMENT
            FROM NU_DOKUMENTI
            WHERE SKLADISTE = :Skladiste
              AND KUPAC = :Kupac
              AND REGISTRACIJA_VOZILA = :Kamion
              AND BROJ_NALOGA = :Nalog
              AND STATUS = 'A'";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;

        cmd.Parameters.Add("Skladiste", OracleDbType.Varchar2).Value = skladiste;
        cmd.Parameters.Add("Kupac", OracleDbType.Varchar2).Value = kupac;
        cmd.Parameters.Add("Kamion", OracleDbType.Varchar2).Value = kamion;
        cmd.Parameters.Add("Nalog", OracleDbType.Int32).Value = nalog;

        var result = await cmd.ExecuteScalarAsync();
        return result as byte[];
    }

    // ---------------------------------------------------------------
    // 2) Preuzimanje PDF-a po broju naloga
    // ---------------------------------------------------------------
    public async Task<byte[]?> GetDocumentByOrderNumberAsync(int brojNaloga)
    {
        const string query = @"
            SELECT DOKUMENT
            FROM NU_DOKUMENTI
            WHERE BROJ_NALOGA = :BrojNaloga AND STATUS = 'A'
            AND DATUM_SLOGA >= ADD_MONTHS(SYSDATE, -6)";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;

        cmd.Parameters.Add("BrojNaloga", OracleDbType.Int32).Value = brojNaloga;

        var result = await cmd.ExecuteScalarAsync();
        if (result == null || result == DBNull.Value)
        {
            Log.Warning("Dokument broj {brojNaloga} nije pronadjen!",brojNaloga);
            return null;
        }
        return result as byte[];
    }

    // ---------------------------------------------------------------
    // 3) Listanje skladista
    // ---------------------------------------------------------------
    public async Task<List<string>> GetAllSkladista()
    {
        var list = new List<string>();
        const string query = "SELECT DISTINCT SKLADISTE FROM NU_DOKUMENTI";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(reader.GetString(0));

        return list;
    }

    // ---------------------------------------------------------------
    // 4) Kupci po skladistu
    // ---------------------------------------------------------------
    public async Task<List<string>> GetKupciPoSkladistu(string skladiste)
    {
        var list = new List<string>();

        const string query =
            "SELECT DISTINCT KUPAC FROM NU_DOKUMENTI WHERE SKLADISTE = :Skladiste AND STATUS = 'A'";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;
        cmd.Parameters.Add("Skladiste", OracleDbType.Varchar2).Value = skladiste;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(reader.GetString(0));

        return list;
    }

    // ---------------------------------------------------------------
    // 5) Kamioni
    // ---------------------------------------------------------------
    public async Task<List<string>> GetKamioniPoSkladistuIKupcu(string skladiste, string kupac)
    {
        var list = new List<string>();

        const string query = @"
            SELECT DISTINCT REGISTRACIJA_VOZILA
            FROM NU_DOKUMENTI
            WHERE SKLADISTE = :Skladiste 
              AND KUPAC = :Kupac
              AND STATUS = 'A'";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;
        cmd.Parameters.Add("Skladiste", OracleDbType.Varchar2).Value = skladiste;
        cmd.Parameters.Add("Kupac", OracleDbType.Varchar2).Value = kupac;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(reader.GetString(0));

        return list;
    }

    // ---------------------------------------------------------------
    // 6) Nalozi
    // ---------------------------------------------------------------
    public async Task<List<int>> GetNaloziPoSkladistuKupcuKamionu(string skladiste, string kupac, string kamion)
    {
        var list = new List<int>();

        const string query = @"
            SELECT DISTINCT BROJ_NALOGA
            FROM NU_DOKUMENTI
            WHERE SKLADISTE = :Skladiste 
              AND KUPAC = :Kupac 
              AND REGISTRACIJA_VOZILA = :Kamion
              AND STATUS = 'A'";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;
        cmd.Parameters.Add("Skladiste", OracleDbType.Varchar2).Value = skladiste;
        cmd.Parameters.Add("Kupac", OracleDbType.Varchar2).Value = kupac;
        cmd.Parameters.Add("Kamion", OracleDbType.Varchar2).Value = kamion;

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(reader.GetInt32(0));

        return list;
    }

    // ---------------------------------------------------------------
    // 7) INSERT
    // ---------------------------------------------------------------
    public async Task PostNalog(NalogPostDto request)
    {
        const string query = @"
            INSERT INTO NU_DOKUMENTI 
                (SKLADISTE, KUPAC, REGISTRACIJA_VOZILA, GODINA_NALOGA, BROJ_NALOGA, DOKUMENT, QR_SINGL, QR_FULL)
            VALUES 
                (:Skladiste, :Kupac, :RegistracijaVozila, :GodinaNaloga, :BrojNaloga, :Dokument, :QrSingl, :QrFull)";

        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var cmd = new OracleCommand(query, conn);
        cmd.BindByName = true;

        AddParametersToCommand(cmd, request);

        await cmd.ExecuteNonQueryAsync();
    }

    // ---------------------------------------------------------------
    // 8) BATCH INSERT + UPDATE
    // ---------------------------------------------------------------
    public async Task PostMultipleNalozi(List<NalogPostDto>? insertList, List<NalogPostDto>? updateList)
    {
        await using var conn = new OracleConnection(_connectionString);
        await conn.OpenAsync();

        await using var tran = conn.BeginTransaction();

        try
        {
            const string insertQuery = @"
                INSERT INTO NU_DOKUMENTI 
                    (SKLADISTE, KUPAC, REGISTRACIJA_VOZILA, GODINA_NALOGA, BROJ_NALOGA, DOKUMENT, QR_SINGL, QR_FULL)
                VALUES 
                    (:Skladiste, :Kupac, :RegistracijaVozila, :GodinaNaloga, :BrojNaloga, :Dokument, :QrSingl, :QrFull)";

            const string updateQuery = @"
                UPDATE NU_DOKUMENTI
                SET SKLADISTE = :Skladiste,
                    KUPAC = :Kupac,
                    REGISTRACIJA_VOZILA = :RegistracijaVozila,
                    GODINA_NALOGA = :GodinaNaloga,
                    BROJ_NALOGA = :BrojNaloga,
                    DOKUMENT = :Dokument,
                    QR_SINGL = :QrSingl,
                    QR_FULL = :QrFull,
                    DATUM_SLOGA = SYSDATE
                WHERE BROJ_NALOGA = :BrojNaloga AND STATUS = 'A'";

            if (insertList is { Count: > 0 })
                await InsertOrUpdate(insertList, conn, tran, insertQuery);

            if (updateList is { Count: > 0 })
                await UpdateOrInsert(updateList, conn, tran, updateQuery, insertQuery);

            await tran.CommitAsync();
        }
        catch (OracleException ex)
        {
            await tran.RollbackAsync();
            throw;
        }
    }

    private static async Task InsertOrUpdate(IEnumerable<NalogPostDto> list, OracleConnection conn, OracleTransaction tran, string query)
    {
        foreach (var r in list)
        {
            await using var cmd = new OracleCommand(query, conn);
            cmd.Transaction = tran;
            cmd.BindByName = true;

            AddParametersToCommand(cmd, r);
            await cmd.ExecuteNonQueryAsync();
            Log.Information($"Uspesno insertovan nalog broj: {r.BrojNaloga}");
        }
    }

    private static async Task UpdateOrInsert(IEnumerable<NalogPostDto> list,
        OracleConnection conn,
        OracleTransaction tran,
        string updateQuery,
        string insertQuery)
    {
        foreach (var r in list)
        {
            // Pokušaj UPDATE
            await using var updateCmd = new OracleCommand(updateQuery, conn);
            updateCmd.Transaction = tran;
            updateCmd.BindByName = true;
            AddParametersToCommand(updateCmd, r);

            var rows = await updateCmd.ExecuteNonQueryAsync();
            
            if (rows == 0)
            {
                // INSERT ako update nije uspeo
                await using var insertCmd = new OracleCommand(insertQuery, conn);
                insertCmd.Transaction = tran;
                insertCmd.BindByName = true;

                AddParametersToCommand(insertCmd, r);
                await insertCmd.ExecuteNonQueryAsync();
                Log.Information($"Uspesan insert naloga broj: {r.BrojNaloga}");
            }
            else
            {
                Log.Information($"Uspesan update naloga broj: {r.BrojNaloga}");
            }
        }
    }

    // ---------------------------------------------------------------
    // 9) Centralizovan set parametara
    // ---------------------------------------------------------------
    private static void AddParametersToCommand(OracleCommand cmd, NalogPostDto r)
    {
        cmd.Parameters.Add("Skladiste", OracleDbType.Varchar2).Value = r.Skladiste;
        cmd.Parameters.Add("Kupac", OracleDbType.Varchar2).Value = r.Kupac;
        cmd.Parameters.Add("RegistracijaVozila", OracleDbType.Varchar2).Value = r.RegistracijaVozila;
        cmd.Parameters.Add("GodinaNaloga", OracleDbType.Int32).Value = r.GodinaNaloga ?? (object)DBNull.Value;
        cmd.Parameters.Add("BrojNaloga", OracleDbType.Int32).Value = r.BrojNaloga;
        cmd.Parameters.Add("Dokument", OracleDbType.Blob).Value = r.DokumentBytes ?? (object)DBNull.Value;
        cmd.Parameters.Add("QrSingl", OracleDbType.Blob).Value = r.QrSinglBytes ?? (object)DBNull.Value;
        cmd.Parameters.Add("QrFull", OracleDbType.Blob).Value = r.QrFullBytes ?? (object)DBNull.Value;
    }
}
