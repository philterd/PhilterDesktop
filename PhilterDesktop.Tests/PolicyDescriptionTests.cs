/*
 * Copyright 2026 Philterd, LLC
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */


using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using LiteDB;
using Phileas.Policy;
using PhilterData;
using PhilterDesktop.PolicyEditing;
using Xunit;
using PhileasPolicy = Phileas.Policy.Policy;

namespace PhilterDesktop.Tests
{
    /// <summary>
    /// A policy's description is part of the policy (metadata.description), so it is exported and imported with
    /// it. Descriptions saved by earlier versions, outside the policy, are moved in without losing any.
    /// </summary>
    public sealed class PolicyDescriptionTests : IDisposable
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Ssn = "{\"identifiers\":{\"ssn\":{}}}";

        private readonly string _dir = Directory.CreateTempSubdirectory("philter-description-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ }
        }

        // ---- The policy ----

        [Fact]
        public void Set_KeepsOtherMetadata_AndIsValid()
        {
            PhileasPolicy policy = PolicySerializer.DeserializeFromJson("{\"metadata\":{\"owner\":{\"team\":\"x\"},\"description\":\"old\"}}");

            PolicyDescription.Set(policy, "Client's \"intake\" forms: café");
            string json = PolicySerializer.SerializeToJson(policy);

            PhileasPolicy saved = PolicySerializer.DeserializeFromJson(json);
            Assert.Equal("Client's \"intake\" forms: café", PolicyDescription.Get(saved));
            Assert.Equal("x", saved.Metadata!["owner"]!["team"]!.GetValue<string>());
            Assert.True(PolicyValidator.Validate(json).IsValid);
        }

        [Theory]
        [InlineData("")]
        [InlineData("  ")]
        [InlineData(null)]
        public void Set_Blank_RemovesIt(string? blank)
        {
            var policy = new PhileasPolicy();
            PolicyDescription.Set(policy, "x");
            PolicyDescription.Set(policy, blank);
            Assert.Null(policy.Metadata);

            policy = PolicySerializer.DeserializeFromJson("{\"metadata\":{\"owner\":\"me\",\"description\":\"x\"}}");
            PolicyDescription.Set(policy, blank);
            Assert.Equal("{\"owner\":\"me\"}", policy.Metadata!.ToJsonString());
        }

        // ---- Descriptions from earlier versions ----

        [Fact]
        public void MoveSaved_MovesTheDescription_AndChangesNothingElse()
        {
            using LiteDatabase db = Database();
            // Written as an earlier version did, with settings this version's engine would rewrite.
            db.GetCollection("policies").Insert(new BsonDocument
            {
                ["_id"] = ObjectId.NewObjectId(), ["Name"] = "mine", ["Description"] = "Tax returns",
                ["Json"] = "{\"identifiers\":{\"stateAbbreviation\":{}},\"metadata\":{\"owner\":\"me\"}}"
            });
            var repo = new PolicyRepository(db);

            PolicyDescription.MoveSaved(repo);

            Assert.Equal("{\"identifiers\":{\"stateAbbreviation\":{}},\"metadata\":{\"owner\":\"me\",\"description\":\"Tax returns\"}}",
                repo.FindByName("mine")!.Json);
            Assert.False(db.GetCollection("policies").FindAll().Single().ContainsKey("Description"));
        }

        [Fact]
        public void MoveSaved_Twice_KeepsAnEditMadeInBetween()
        {
            using LiteDatabase db = Database();
            var repo = new PolicyRepository(db);
            repo.Insert(new PolicyEntity { Name = "mine", Json = Ssn, Description = "old" });
            PolicyDescription.MoveSaved(repo);
            PolicyEntity entity = repo.FindByName("mine")!;
            entity.Json = entity.Json.Replace("old", "new");
            repo.Update(entity);

            PolicyDescription.MoveSaved(repo);

            Assert.Contains("\"new\"", repo.FindByName("mine")!.Json);
        }

        [Theory]
        [InlineData("")] // refused as blank when redacting, so it must stay blank
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{\"metadata\":\"text\"}")]
        [InlineData("{\"identifiers\":{},\"identifiers\":{},\"metadata\":{}}")]
        public void MoveSaved_PolicyThatCannotBeRead_KeepsTheDescription(string json)
        {
            using LiteDatabase db = Database();
            var repo = new PolicyRepository(db);
            repo.Insert(new PolicyEntity { Name = "mine", Json = json, Description = "Tax returns" });

            PolicyDescription.MoveSaved(repo);

            Assert.Equal("Tax returns", repo.FindByName("mine")!.Description);
            Assert.Equal(json, repo.FindByName("mine")!.Json ?? string.Empty); // the database stores "" as null
        }

        [Fact]
        public void Starting_MovesSavedDescriptions() => DpiLayoutTests.Sta(() =>
        {
            using LiteDatabase db = Database();
            var repo = new PolicyRepository(db);
            repo.Insert(new PolicyEntity { Name = "mine", Json = Ssn, Description = "Tax returns" });

            using (new MainForm(db, startMinimized: false)) { }

            Assert.Equal("Tax returns", Saved(repo, "mine"));
            Assert.Null(repo.FindByName("mine")!.Description);
        });

        // ---- The Policy Editor ----

        [Fact]
        public void Editor_ShowsTheDescription_AndSavesAnEdit() => WithEditor(
            new PolicyEntity { Name = "default", Json = "{\"metadata\":{\"owner\":\"me\",\"description\":\"Tax returns\"}}" }, (editor, repo) =>
        {
            Assert.Equal("Tax returns", Box(editor).Text);

            Box(editor).Text = "Bank statements";
            Assert.True(Save(editor));

            Assert.Equal("Bank statements", Saved(repo, "default"));
            Assert.Contains("\"owner\":\"me\"", repo.FindByName("default")!.Json);
            Assert.Null(repo.FindByName("default")!.Description);
        });

        [Fact]
        public void Editor_ShowsAndMovesADescriptionThatWasLeftBehind() => WithEditor(
            new PolicyEntity { Name = "default", Json = "", Description = "Tax returns" }, (editor, repo) =>
        {
            Assert.Equal("Tax returns", Box(editor).Text);

            Assert.True(Save(editor));

            Assert.Equal("Tax returns", Saved(repo, "default"));
            Assert.Null(repo.FindByName("default")!.Description);
        });

        [Fact]
        public void Editor_DescriptionWithLineBreaks_IsShownOnOneLine_AndKept() => WithEditor(
            new PolicyEntity { Name = "default", Json = "{\"metadata\":{\"description\":\"one\\ntwo\"}}" }, (editor, repo) =>
        {
            Assert.Equal("one two", Box(editor).Text);

            Assert.True(Save(editor));

            Assert.Equal("one\ntwo", Saved(repo, "default"));
        });

        [Fact]
        public void ExportThenImport_BringsTheDescription() => WithEditor(new PolicyEntity { Name = "default", Json = Ssn }, (editor, repo) =>
        {
            string file = Path.Combine(_dir, "shared.json");
            Box(editor).Text = "A client's café"; // not saved yet, like the other edits an export includes
            editor.ExportTo(file);

            string exported = File.ReadAllText(file);
            Assert.Contains("\"description\": \"A client's café\"", exported);
            Assert.True(PolicyValidator.Validate(exported).IsValid);

            typeof(PolicyEditorForm).GetField("_dirty", Flags)!.SetValue(editor, false);
            editor.ImportFrom(file);

            Assert.Equal("A client's café", Saved(repo, "shared"));
            Assert.Equal("A client's café", Box(editor).Text);
        });

        // Every template's description must be one the schema accepts.
        [Fact]
        public void Templates_WithTheirDescriptions_AreValid() => Assert.All(PolicyTemplates.All, template =>
        {
            PhileasPolicy policy = PolicyLoader.LoadForEditing(template.BuildJson());
            PolicyDescription.Set(policy, template.Description);
            Assert.True(PolicyValidator.Validate(PolicySerializer.SerializeToJson(policy)).IsValid);
        });

        // ---- helpers ----

        private LiteDatabase Database() => new(Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db"));

        private static string Saved(PolicyRepository repo, string name) =>
            PolicyDescription.Get(PolicySerializer.DeserializeFromJson(repo.FindByName(name)!.Json));

        private static TextBox Box(PolicyEditorForm editor) =>
            (TextBox)typeof(PolicyEditorForm).GetField("_description", Flags)!.GetValue(editor)!;

        private static bool Save(PolicyEditorForm editor) =>
            (bool)typeof(PolicyEditorForm).GetMethod("SaveCurrent", Flags)!.Invoke(editor, null)!;

        private void WithEditor(PolicyEntity policy, Action<PolicyEditorForm, PolicyRepository> test) => DpiLayoutTests.Sta(() =>
        {
            using LiteDatabase db = Database();
            var repo = new PolicyRepository(db);
            repo.Insert(policy);
            using var editor = new PolicyEditorForm(repo)
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), ShowInTaskbar = false
            };
            editor.Show();
            Application.DoEvents();
            try { test(editor, repo); }
            finally
            {
                typeof(PolicyEditorForm).GetField("_dirty", Flags)!.SetValue(editor, false); // close without the save prompt
                editor.Close();
            }
        });
    }
}
