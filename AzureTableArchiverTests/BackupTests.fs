// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
module BackupTests

open System
open System.IO
open System.Threading
open System.Threading.Tasks
open Azure
open Azure.Data.Tables
open Azure.Data.Tables.Models
open Expecto
open Moq
open AzureTableArchiver
open MockTables

[<Tests>]
let tests =
    testList "Backup" [
        testAsync "List tables with continuation" {
            let mutable disposed = false
            let mutable calls = 0
            let pages = pageable (fun token ->
                calls <- calls + 1
                let names, next =
                    match token with
                    | null -> ["foo"; "bar"; "baz"], "next"
                    | "next" -> ["fizz"; "buzz"], null
                    | _ -> failtest "Unexpected continuation token"
                page next (names |> List.map (fun name -> TableModelFactory.TableItem(name))) |> Task.FromResult) (fun () -> disposed <- true)
            let client = Mock<TableServiceClient>(MockBehavior.Strict)
            client.Setup(fun c -> c.QueryAsync(It.IsAny<string>(), It.IsAny<Nullable<int>>(), It.IsAny<CancellationToken>())).Returns(pages) |> ignore
            let! tables = Backup.listStorageTables client.Object
            Expect.sequenceEqual tables ["foo"; "bar"; "baz"; "fizz"; "buzz"] "Incorrect tables returned"
            Expect.equal calls 2 "All pages must be queried"
            Expect.isTrue disposed "Table listing enumerator must be disposed"
        }
        testAsync "Dump table to files" {
            let rows = [
                entity "one" "thing" ["foo", box "bar"]
                entity "one" "more" ["foo", box "baz"]
                entity "another" "item" ["foo", box 13]
            ]
            let client = clientForTable "table1" (AsyncPageable.FromPages([page null rows]))
            let path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())
            try
                do! Backup.dumpTableToJsonFiles client ("table1", path)
                for partition, row in ["one", "thing"; "one", "more"; "another", "item"] do
                    Expect.isTrue (File.Exists(Path.Combine(path, "table1", partition, row + ".json"))) "Row file must exist"
            finally
                if Directory.Exists path then Directory.Delete(path, true)
        }
        testAsync "Backup multiple tables to directories and files" {
            let names = ["table1"; "table2"; "table3"]
            let client = Mock<TableServiceClient>(MockBehavior.Strict)
            client.Setup(fun c -> c.QueryAsync(It.IsAny<string>(), It.IsAny<Nullable<int>>(), It.IsAny<CancellationToken>()))
                .Returns(AsyncPageable.FromPages([page null (names |> List.map (fun name -> TableModelFactory.TableItem(name)))])) |> ignore
            for name in names do
                let table = Mock<TableClient>(MockBehavior.Strict)
                table.Setup(fun t -> t.QueryAsync<TableEntity>(It.IsAny<string>(), It.IsAny<Nullable<int>>(), It.IsAny<System.Collections.Generic.IEnumerable<string>>(), It.IsAny<CancellationToken>()))
                    .Returns(AsyncPageable.FromPages([page null [entity "partition" name ["foo", box name]]])) |> ignore
                client.Setup(fun c -> c.GetTableClient(name)).Returns(table.Object) |> ignore
            let! path = Backup.BackupTables client.Object
            try
                for name in names do
                    Expect.isTrue (File.Exists(Path.Combine(path, name, "partition", name + ".json"))) "Every table must be backed up"
            finally
                if Directory.Exists path then Directory.Delete(path, true)
        }
    ]