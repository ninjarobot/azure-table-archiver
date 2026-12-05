// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
namespace AzureTableArchiver

open Azure.Data.Tables
open EntitySerialization

module Restore =

    /// Reads a legacy JSON archive into an Azure.Data.Tables entity.
    let entityFromJsonFile (partition:string) (rowKey:string) (filePath:string) : Async<TableEntity> =
        async {
            let! json = System.IO.File.ReadAllTextAsync filePath |> Async.AwaitTask
            return TableEntity(partition,rowKey).LoadJson json
        }

    /// Reads files in each table partition directory in parallel and inserts or replaces the record in each table.
    let restoreTables (tableServiceClient:TableServiceClient) : RestoreTables =
        fun (filePath:FilePath) ->
            async {
                let! cancellationToken = Async.CancellationToken
                let tableDirectories = filePath |> System.IO.Directory.GetDirectories
                do! tableDirectories |> Seq.map (fun tableDir ->
                    async {
                        let tableName = System.IO.DirectoryInfo(tableDir).Name
                        let table = tableServiceClient.GetTableClient tableName
                        do! table.CreateIfNotExistsAsync(cancellationToken) |> Async.AwaitTask |> Async.Ignore
                        let partitionDirectories = tableDir |> System.IO.Directory.GetDirectories
                        for partitionDir in partitionDirectories do
                            let partition = System.IO.DirectoryInfo(partitionDir).Name
                            let rowFiles = partitionDir |> System.IO.Directory.GetFiles
                            do!
                                rowFiles |> Seq.map (fun rowFile ->
                                    async {
                                        let rowKey = System.IO.FileInfo(System.IO.Path.GetFileNameWithoutExtension rowFile).Name
                                        let! entity = entityFromJsonFile partition rowKey rowFile
                                        do! table.UpsertEntityAsync(entity, TableUpdateMode.Replace, cancellationToken) |> Async.AwaitTask |> Async.Ignore
                                    }
                                ) |> Async.Parallel |> Async.Ignore // rows in parallel
                    }) |> Async.Parallel |> Async.Ignore // and tables in parallel
            }
