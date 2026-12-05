// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
namespace AzureTableArchiver

open System
open System.IO
open Azure.Data.Tables
open EntitySerialization

module Backup =

    /// Use a generated filepath.
    let GeneratedBackupPath = Option<FilePath>.None

    /// List tables and then create backups of each one in parallel.
    let backupTables : BackupTables =
        fun listTables dumpTable backupPath ->
            async {
                let! tables = listTables
                let backupPath = backupPath |> Option.defaultValue (Path.Combine (Path.GetTempPath (), Guid.NewGuid().ToString()))
                do! tables
                    |> Seq.map (fun table -> (table, backupPath) |> dumpTable)
                    |> Async.Parallel // Download and write backups of all tables in parallel
                    |> Async.Ignore
                return backupPath
            }

    /// List all of the storage tables in the account.
    let listStorageTables (tableServiceClient:TableServiceClient) : ListTables =
        async {
            let! cancellationToken = Async.CancellationToken
            let pages = tableServiceClient.QueryAsync(cancellationToken = cancellationToken).AsPages().GetAsyncEnumerator(cancellationToken)
            let names = ResizeArray<string>()
            let rec getTables () =
                async {
                    let! hasPage = pages.MoveNextAsync().AsTask() |> Async.AwaitTask
                    if hasPage then
                        for table in pages.Current.Values do names.Add table.Name
                        return! getTables ()
                }
            try
                do! getTables ()
                return List.ofSeq names
            finally
                pages.DisposeAsync().AsTask().GetAwaiter().GetResult()
        }

    /// Query for all the data in the table and write each record to a JSON file.
    let dumpTableToJsonFiles (tableServiceClient:TableServiceClient) : DumpTable =
        fun (tableName, filePath) ->
            async {
                let! cancellationToken = Async.CancellationToken
                let table = tableServiceClient.GetTableClient tableName
                let pages = table.QueryAsync<TableEntity>(cancellationToken = cancellationToken).AsPages().GetAsyncEnumerator(cancellationToken)
                let rec queryAndWrite () =
                    async {
                        let! hasPage = pages.MoveNextAsync().AsTask() |> Async.AwaitTask
                        if hasPage then
                            for entity in pages.Current.Values do
                                let filename = System.IO.Path.Combine(filePath, tableName, entity.PartitionKey, $"{entity.RowKey}.json")
                                System.IO.Directory.CreateDirectory(System.IO.Path.Combine(filePath, tableName, entity.PartitionKey)) |> ignore
                                do! System.IO.File.WriteAllTextAsync(filename, entity.ToJson(), cancellationToken) |> Async.AwaitTask
                            // Consume and write one page before requesting the next.
                            return! queryAndWrite ()
                    }
                try
                    do! queryAndWrite ()
                finally
                    pages.DisposeAsync().AsTask().GetAwaiter().GetResult()
            }

    /// Backs tables up to a generated directory in the temporary folder.
    let BackupTables (tableClient:TableServiceClient) =
        backupTables (listStorageTables tableClient) (dumpTableToJsonFiles tableClient) GeneratedBackupPath

