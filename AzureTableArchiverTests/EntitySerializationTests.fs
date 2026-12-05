// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.
module EntitySerializationTests

open System
open System.IO
open Expecto
open Azure.Data.Tables
open AzureTableArchiver
open EntitySerialization

[<Tests>]
let entityPropertyTests =
    testList "Decoding archive properties" [
        test "Check Defaults" {
            let defaultPropVal = PropertyValue.Default
            Expect.isNull defaultPropVal.BinaryValue "BinaryValue wasn't null"
            Expect.isFalse defaultPropVal.BooleanValue.HasValue "BooleanValue had a value"
            Expect.isFalse defaultPropVal.DoubleValue.HasValue "DoubleValue had a value"
            Expect.isFalse defaultPropVal.GuidValue.HasValue "GuidValue had a value"
            Expect.isFalse defaultPropVal.Int32Value.HasValue "Int32Value had a value"
            Expect.isFalse defaultPropVal.Int64Value.HasValue "Int64Value had a value"
            Expect.isNull defaultPropVal.StringValue "StringValue wasn't null"
            Expect.isFalse defaultPropVal.DateTimeValue.HasValue "DateTimeValue had a value"
            Expect.equal defaultPropVal.EdmType EdmType.String "Default EdmType should be a string"
        }
        test "Creates Binary EntityProperty" {
            let prop =
                { PropertyValue.Default with BinaryValue = [| 0uy; 1uy; 2uy; 3uy |]; EdmType = EdmType.Binary }
                |> PropertyValue.AsObject
            Expect.sequenceEqual (unbox<byte array> prop) [| 0uy; 1uy; 2uy; 3uy |] "Binary archive must decode to bytes"
        }
        test "Creates Boolean EntityProperty" {
            let prop =
                { PropertyValue.Default with BooleanValue = Nullable(true); EdmType = EdmType.Boolean }
                |> PropertyValue.AsObject
            Expect.equal (unbox<bool> prop) true "Boolean archive must decode to bool"
        }
        test "Creates Double EntityProperty" {
            let prop =
                { PropertyValue.Default with DoubleValue = Nullable(0.3); EdmType = EdmType.Double }
                |> PropertyValue.AsObject
            Expect.equal (unbox<double> prop) 0.3 "Double archive must decode to double"
        }
        test "Creates Guid EntityProperty" {
            let guid = Guid("5e020cd0-cfd7-4416-b8cf-d8f57e15a9b3")
            let prop =
                { PropertyValue.Default with GuidValue = Nullable(guid); EdmType = EdmType.Guid }
                |> PropertyValue.AsObject
            Expect.equal (unbox<Guid> prop) guid "Guid archive must decode to Guid"
        }
        test "Creates Int32 EntityProperty" {
            let prop =
                { PropertyValue.Default with Int32Value = Nullable(1234); EdmType = EdmType.Int32 }
                |> PropertyValue.AsObject
            Expect.equal (unbox<int> prop) 1234 "Int32 archive must decode to int"
        }
        test "Creates Int64 EntityProperty" {
            let prop =
                { PropertyValue.Default with Int64Value = Nullable(1234L); EdmType = EdmType.Int64 }
                |> PropertyValue.AsObject
            Expect.equal (unbox<int64> prop) 1234L "Int64 archive must decode to int64"
        }
        test "Creates String EntityProperty" {
            let prop =
                { PropertyValue.Default with StringValue = "abcdefg"; EdmType = EdmType.String }
                |> PropertyValue.AsObject
            Expect.equal (unbox<string> prop) "abcdefg" "String archive must decode to string"
        }
        test "Creates DateTime EntityProperty" {
            let now = DateTime.Now
            let prop =
                { PropertyValue.Default with DateTimeValue = Nullable(now); EdmType = EdmType.DateTime }
                |> PropertyValue.AsObject
            Expect.equal (unbox<DateTime> prop) now "DateTime archive must decode to DateTime"
        }
    ]

[<Tests>]
let propertyValueTests =
    testList "Building PropertyValue" [
        test "Creates Binary PropertyValue" {
            let prop = box [|0uy; 1uy; 2uy; 3uy|] |> PropertyValue.OfObject
            Expect.sequenceEqual [| 0uy; 1uy; 2uy; 3uy |] prop.BinaryValue "Expecting a byte array value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Binary "Incorrect EdmType"
        }
        test "Creates Boolean PropertyValue" {
            let prop = box true |> PropertyValue.OfObject
            Expect.equal true prop.BooleanValue.Value "Expecting a boolean true on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Boolean "Incorrect EdmType"
        }
        test "Creates Double PropertyValue" {
            let prop = box 1.23 |> PropertyValue.OfObject
            Expect.equal 1.23 prop.DoubleValue.Value "Expecting a double value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Double "Incorrect EdmType"
        }
        test "Creates Guid PropertyValue" {
            let guid = Guid("93a7a7e7-9fef-4ad0-a4e4-b77889738d29")
            let prop = box guid |> PropertyValue.OfObject
            Expect.equal guid prop.GuidValue.Value "Expecting a GUID value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Guid "Incorrect EdmType"
        }
        test "Creates Int32 PropertyValue" {
            let prop = box 123 |> PropertyValue.OfObject
            Expect.equal 123 prop.Int32Value.Value "Expecting an int32 value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Int32 "Incorrect EdmType"
        }
        test "Creates Int64 PropertyValue" {
            let prop = box 1234L |> PropertyValue.OfObject
            Expect.equal 1234L prop.Int64Value.Value "Expecting an int64 value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.Int64 "Incorrect EdmType"
        }
        test "Creates String PropertyValue" {
            let prop = box "Hello world" |> PropertyValue.OfObject
            Expect.equal "Hello world" prop.StringValue "Expecting a string value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.String "Incorrect EdmType"
        }
        test "Creates DateTime PropertyValue" {
            let now = DateTime.Now
            let prop = box now |> PropertyValue.OfObject
            Expect.equal now prop.DateTimeValue.Value "Expecting a datetime value on the PropertyValue"
            Expect.equal prop.EdmType EdmType.DateTime "Incorrect EdmType"
        }
    ]

[<Tests>]
let dynamicEntityJson =
    testList "DynamicEntity to/from JSON" [
        test "Legacy archive preserves all eight EDM types and numeric identifiers" {
            // Generated by the original Cosmos Table 1.0.8 serializer, not the new implementation.
            let json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-entity.json")).Trim()
            let entity = TableEntity("partition", "row").LoadJson(json)
            Expect.equal (entity.GetString("text")) "legacy" "String must decode"
            Expect.sequenceEqual (entity.GetBinary("binary")) [| 0uy; 1uy; 255uy |] "Binary must decode"
            Expect.equal (entity.GetBoolean("boolean").Value) true "Boolean must decode"
            Expect.equal (entity.GetDateTime("datetime").Value) (DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)) "DateTime must decode"
            Expect.equal (entity.GetDouble("double").Value) 1.25 "Double must decode"
            Expect.equal (entity.GetGuid("guid").Value) (Guid("93a7a7e7-9fef-4ad0-a4e4-b77889738d29")) "Guid must decode"
            Expect.equal (entity.GetInt32("int32").Value) Int32.MinValue "Int32 must decode without widening"
            Expect.equal (entity.GetInt64("int64").Value) Int64.MaxValue "Int64 must decode without precision loss"
            Expect.equal (entity.ToJson()) json "New archives must retain the legacy wire format"
        }
        test "Server metadata is excluded from archives" {
            let entity = TableEntity("partition", "row")
            entity.Timestamp <- Nullable(DateTimeOffset.UtcNow)
            entity.ETag <- Azure.ETag("server-etag")
            entity.["text"] <- box "value"
            Expect.equal (entity.ToJson()) """{"text":{"EdmType":0,"StringValue":"value"}}""" "Keys, timestamp and etag must not be restored as custom properties"
        }
        test "DateTimeOffset is encoded as legacy UTC DateTime" {
            let value = DateTimeOffset(2024, 1, 2, 5, 4, 5, TimeSpan.FromHours(2.0))
            let prop = PropertyValue.OfObject(box value)
            Expect.equal prop.EdmType EdmType.DateTime "Offsets use the legacy date type"
            Expect.equal prop.DateTimeValue.Value value.UtcDateTime "Must preserve the instant in UTC"
        }
        test "BinaryData is encoded as legacy binary" {
            let prop = PropertyValue.OfObject(box (BinaryData([| 0uy; 255uy |])))
            Expect.equal prop.EdmType EdmType.Binary "BinaryData must use the legacy binary type"
            Expect.sequenceEqual prop.BinaryValue [| 0uy; 255uy |] "BinaryData must preserve bytes"
        }
        test "Null property values remain null" {
            let entity = TableEntity().LoadJson("""{"text":{"EdmType":0},"number":{"EdmType":6},"binary":{"EdmType":1}}""")
            Expect.isNull entity.["text"] "Null string must remain null"
            Expect.isNull entity.["number"] "Null nullable number must remain null"
            Expect.isNull entity.["binary"] "Null binary must remain null"
            Expect.isNull (PropertyValue.AsObject(PropertyValue.OfObject(null))) "Null CLR property must round trip"
        }
        test "Unsupported CLR types fail rather than silently losing data" {
            Expect.throwsT<ArgumentException> (fun () -> PropertyValue.OfObject(box 1M) |> ignore) "Unsupported table properties must be rejected"
        }
        test "Unknown archive EDM types are rejected" {
            Expect.throwsT<ArgumentException> (fun () -> TableEntity().LoadJson("""{"value":{"EdmType":99}}""") |> ignore) "Unknown types must not be silently converted to null"
        }
        test "Backup accepts the Azure.Data.Tables service client" {
            let backupModule = typeof<PropertyValue>.Assembly.GetType("AzureTableArchiver.Backup")
            let parameter = backupModule.GetMethod("BackupTables").GetParameters().[0]
            Expect.equal parameter.ParameterType.FullName "Azure.Data.Tables.TableServiceClient" "Public API must use the supported Tables SDK"
        }
        test "DynamicEntity serializes to JSON without nulls PropertyValue fields" {
            let entity = TableEntity("somepartition","somerow")
            entity.["Foo"] <- box "bar"
            entity.["Count"] <- box 123
            let json = entity.ToJson ()
            Expect.isFalse (json.Contains "BooleanValue") "null field from PropertyValue was included in JSON payload"
            Expect.equal
                json
                """{"Foo":{"EdmType":0,"StringValue":"bar"},"Count":{"EdmType":6,"Int32Value":123}}"""
                "JSON serialization has incorrect structure."
        }
        test "DynamicEntity deserializes from JSON with correct EntityProperty types" {
            let entity =
                TableEntity("somepartition","somerow")
                    .LoadJson """{"Foo":{"EdmType":0,"StringValue":"bar"},"Count":{"EdmType":6,"Int32Value":123}}"""
            Expect.hasLength entity 4 "Two custom properties plus keys must be present"
            Expect.equal (entity.GetString("Foo")) "bar" "Incorrect value for 'Foo' after deserialization"
            Expect.equal (entity.GetInt32("Count").Value) 123 "Incorrect value for 'Count' after deserialization"
        }
    ]
