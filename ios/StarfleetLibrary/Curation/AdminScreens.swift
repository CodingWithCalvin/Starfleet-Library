import SwiftUI

struct AdminScreen: View {
    @EnvironmentObject private var session: LibrarySession
    var body: some View {
        Group {
            if session.isAdmin {
                CurationContent(path: "/api/admin/overview") { summary in
                    List {
                        Section("Moderation") {
                            NavigationLink { AdminReportsScreen() } label: {
                                LabeledContent("Reports", value: String(summary["reports"].int))
                            }
                            NavigationLink { ReviewScreen(mine: false) } label: {
                                LabeledContent("Pending submissions", value: String(summary["pending"].int))
                            }
                        }
                        Section("Administration") {
                            NavigationLink { AdminDirectory(members: false) } label: {
                                LabeledContent("Book definitions", value: "\(summary["approved"].int) approved")
                            }
                            NavigationLink("Members") { AdminDirectory(members: true) }
                        }
                        if summary["bootstrap"]["closedAt"].isNull {
                            Section { NavigationLink("Initial catalog import") { BootstrapScreen() } }
                        }
                    }
                }
            } else {
                ContentUnavailableView("Administrator access required", systemImage: "person.badge.key")
            }
        }.navigationTitle("Administration")
    }
}

private struct AdminDirectory: View {
    let members: Bool
    @EnvironmentObject private var session: LibrarySession
    @State private var search = ""
    @State private var query = ""
    @State private var offset = 0
    private var limit: Int { members ? 50 : 100 }
    private var endpoint: String { members ? "/api/admin/members" : "/api/admin/definitions" }

    var body: some View {
        CurationContent(path: endpoint, query: ["q": query, "skip": String(offset)]) { page in
            List {
                if !members && session.isAdmin {
                    NavigationLink { CatalogWorkbookScreen() } label: {
                        Label("Catalog workbook", systemImage: "tablecells")
                    }
                }
                if page["items"].items.isEmpty { Text(members ? "No matching members." : "No matching book definitions.") }
                ForEach(page["items"].items, id: \.recordID) { item in
                    if members {
                        NavigationLink { AdminMember(member: item) } label: {
                            VStack(alignment: .leading) {
                                CurationPerson(name: item["displayName"].text, avatar: item["avatarUrl"].text)
                                Text(memberAccess(item)).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                    } else {
                        NavigationLink { AdminDefinition(id: item["id"].text) } label: {
                            VStack(alignment: .leading, spacing: 4) {
                                Text(item["title"].text).font(.headline)
                                Text([item["isbn13"].text, definitionStatus(item)].filter { !$0.isEmpty }.joined(separator: " · ")).font(.caption)
                                if let label = item.linkedEditionLabel { LinkedEditionBadge(text: label) }
                                if !item["pendingProposalId"].isNull { Text("Revision awaiting review").font(.caption).foregroundStyle(.tint) }
                            }
                        }
                    }
                }
                Section {
                    HStack {
                        Button("Previous") { offset = max(0, offset - limit) }.disabled(offset == 0)
                        Spacer()
                        Text("\(page["total"].int) \(members ? "members" : "definitions")").font(.caption)
                        Spacer()
                        Button("Next") { offset += limit }.disabled(offset + limit >= page["total"].int)
                    }.buttonStyle(.borderless)
                }
            }
        }
        .searchable(text: $search, prompt: members ? (session.isOwner ? "Name or email" : "Member name") : "Title or ISBN")
        .onSubmit(of: .search) { query = search; offset = 0 }
        .onChange(of: search) { _, new in if new.isEmpty { query = ""; offset = 0 } }
        .navigationTitle(members ? "Members" : "Book definitions")
    }
}

private func definitionStatus(_ definition: JSON) -> String {
    if definition["withdrawn"].flag { return "Withdrawn" }
    return definition["version"].int == 0 ? "Awaiting approval" : "Approved revision \(definition["version"].int)"
}

private func memberAccess(_ member: JSON) -> String {
    let role = member["isOwner"].flag ? "Owner" : (member["isAdmin"].flag ? "Administrator" : "Member")
    return member["suspended"].flag ? role + " · Suspended" : role
}

private struct AdminDefinition: View {
    let id: String
    var body: some View {
        CurationContent(path: "/api/admin/definitions/" + id) { response in
            let definition = response["definition"]
            let metadata = CurationLabels.unpack(definition["approvedMetadata"])
            let published = definition["version"].int > 0
            let withdrawn = definition["withdrawn"].flag
            List {
                Section(definition["title"].text) {
                    Text(definitionStatus(definition))
                    if let label = response.linkedEditionLabel {
                        NavigationLink {
                            LinkedEditionsScreen(editionID: id) { linked in AdminDefinition(id: linked["id"].text) }
                        } label: { LinkedEditionBadge(text: label) }
                    }
                    if published { MetadataRows(metadata: metadata) }
                }
                if published {
                    Section {
                        if !withdrawn {
                            let edition: JSON = .object(["id": .string(id), "workId": definition["workId"], "version": definition["version"], "metadata": metadata])
                            NavigationLink("Propose correction") {
                                DefinitionEditor(edition: edition)
                            }
                            NavigationLink("Link editions") { EditionLinkScreen(edition: edition) }
                            NavigationLink("Choose featured cover") { FeaturedCoverScreen(edition: edition) }
                        }
                        NavigationLink(withdrawn ? "Restore approved definition" : "Withdraw definition") {
                            ReasonScreen(title: withdrawn ? "Restore definition" : "Withdraw definition",
                                         detail: withdrawn ? "Restore this definition to the catalog." : "Withdrawing a definition prevents new additions. Existing owners keep their copies.",
                                         path: "/api/admin/definitions/\(id)/availability", fields: ["withdrawn": .bool(!withdrawn)], destructive: !withdrawn)
                        }
                    }
                }
                Section("Submissions") {
                    ForEach(response["proposals"].items, id: \.recordID) { row in
                        NavigationLink {
                            ProposalScreen(id: row["id"].text)
                        } label: {
                            VStack(alignment: .leading) {
                                Text(CurationLabels.choice(CurationLabels.states, row["state"]))
                                if !row["targetEditionId"].isNull { Label(EditionLinkLabels.heading(for: row["state"].int), systemImage: "link").font(.caption) }
                                if !row["coverEditionId"].isNull { Label("Featured cover", systemImage: "photo").font(.caption) }
                                Text("Based on revision \(row["baseVersion"].int) · \(CurationLabels.date(row["submittedAt"]))").font(.caption)
                            }
                        }
                    }
                }
                Section("Audit history") {
                    if response["audit"].items.isEmpty { Text("No recorded decisions.") }
                    ForEach(response["audit"].items, id: \.recordID) { entry in
                        VStack(alignment: .leading, spacing: 4) {
                            Text(entry["action"].text).font(.headline)
                            Text(entry["reason"].text)
                            Text(CurationLabels.date(entry["createdAt"])).font(.caption)
                        }
                    }
                }
            }
        }.navigationTitle("Book definition").navigationBarTitleDisplayMode(.inline)
    }
}

private struct AdminReportsScreen: View {
    @State private var offset = 0
    var body: some View {
        CurationContent(path: "/api/admin/reports", query: ["skip": String(offset)]) { reports in
            List {
                if reports.items.isEmpty { Text("No reports awaiting review.") }
                ForEach(reports.items, id: \.recordID) { item in
                    Section {
                        Text(item["reason"].text)
                        Text(CurationLabels.date(item["createdAt"])).font(.caption)
                        if item["isProposal"].flag {
                            NavigationLink("Inspect submission") { ProposalScreen(id: item["subjectId"].text) }
                        } else {
                            NavigationLink("Inspect book definition") { AdminDefinition(id: item["subjectId"].text) }
                        }
                        NavigationLink("Resolve report") {
                            ReasonScreen(title: "Resolve report", detail: "Record the outcome of your investigation.", path: "/api/admin/reports/\(item["id"].text)/resolve")
                        }
                    }
                }
                if offset > 0 || reports.items.count == 200 {
                    HStack {
                        Button("Previous") { offset = max(0, offset - 200) }.disabled(offset == 0)
                        Spacer()
                        Button("Next") { offset += 200 }.disabled(reports.items.count < 200)
                    }.buttonStyle(.borderless)
                }
            }
        }.navigationTitle("Reports")
    }
}

private struct AdminMember: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let member: JSON
    @State private var admin: Bool
    @State private var suspended: Bool
    @State private var reason = ""
    @StateObject private var feedback = AccountFeedback()

    init(member: JSON) {
        self.member = member
        _admin = State(initialValue: member["isAdmin"].flag)
        _suspended = State(initialValue: member["suspended"].flag)
    }

    var body: some View {
        Form {
            Section {
                CurationPerson(name: member["displayName"].text, avatar: member["avatarUrl"].text)
                LabeledContent("Access", value: memberAccess(member))
                if !member["email"].text.isEmpty { LabeledContent("Email", value: member["email"].text) }
            }
            if session.isOwner && !member["isOwner"].flag && member["id"] != session.member["id"] {
                Section("Account access") {
                    Toggle("Administrator", isOn: $admin)
                    Toggle("Suspended", isOn: $suspended)
                    TextField("Reason for the change", text: $reason, axis: .vertical)
                        .onChange(of: reason) { _, _ in feedback.clear("reason") }
                    feedback.feedback("reason")
                    Button("Save access changes") {
                        feedback.run("save") {
                            _ = try await session.post("/api/admin/members/" + member["id"].text,
                                                       .object(["isAdmin": .bool(admin), "suspended": .bool(suspended), "reason": .string(reason)]))
                            session.changed()
                            dismiss()
                        }
                    }.disabled(feedback.active != nil || reason.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ||
                        (admin == member["isAdmin"].flag && suspended == member["suspended"].flag))
                    feedback.feedback("save")
                }
                if !member["isAdmin"].flag {
                    Section("Danger zone") {
                        NavigationLink { AdminDeleteMember(member: member) { dismiss() } } label: {
                            Text("Delete member account").foregroundStyle(.red)
                        }
                    }
                }
            }
        }.navigationTitle("Member")
    }
}

private struct AdminDeleteMember: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let member: JSON
    let onDeleted: () -> Void
    @State private var confirmation = ""
    @State private var reason = ""
    @StateObject private var feedback = AccountFeedback()
    private var identifier: String { member["email"].text.isEmpty ? member["displayName"].text : member["email"].text }
    var body: some View {
        Form {
            Section {
                Text("This permanently deletes the member’s account, collection, and wishlist. Shared book definitions remain in the catalog.")
                Text("Enter \(identifier) to confirm.")
                TextField("Account identifier", text: $confirmation).textInputAutocapitalization(.never).autocorrectionDisabled()
                    .onChange(of: confirmation) { _, _ in feedback.clear("confirmation") }
                feedback.feedback("confirmation")
                TextField("Reason for deletion", text: $reason, axis: .vertical)
                    .onChange(of: reason) { _, _ in feedback.clear("reason") }
                feedback.feedback("reason")
            }
            Button("Permanently delete account", role: .destructive) {
                feedback.run("delete") {
                    _ = try await session.delete("/api/admin/members/" + member["id"].text, .object(["confirmation": .string(confirmation), "reason": .string(reason)]))
                    session.changed()
                    dismiss()
                    onDeleted()
                }
            }.disabled(feedback.active != nil || confirmation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || reason.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            feedback.feedback("delete")
        }.navigationTitle("Delete member")
    }
}

private struct BootstrapScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @State private var proposal = ""
    var body: some View {
        CurationContent(path: "/api/admin/overview") { overview in
            let batch = overview["bootstrap"]
            List {
                if batch.isNull {
                    NavigationLink("Start initial import") {
                        ReasonScreen(title: "Start initial import", detail: "This exception can be opened once. Confirm the initial catalog is backed up and ready for review.", path: "/api/bootstrap", requiresReason: false)
                    }
                } else if batch["closedAt"].isNull {
                    Section("Stage a definition") {
                        TextField("Your submission ID", text: $proposal).textInputAutocapitalization(.never).autocorrectionDisabled()
                        CurationAction(title: "Stage definition", disabled: UUID(uuidString: proposal) == nil) {
                            _ = try await session.post("/api/bootstrap/\(batch["id"].text)/stage/" + proposal)
                            proposal = ""
                            session.changed()
                        }
                    }
                    Section("Staged definitions") {
                        ForEach(overview["staged"].items, id: \.recordID) { staged in
                            let title = CurationLabels.unpack(staged["metadata"])["title"].text
                            NavigationLink(title) { ProposalScreen(id: staged["id"].text) }
                            NavigationLink("Approve \(title)") {
                                ReasonScreen(title: "Approve initial definition", detail: "Record how you verified this edition and its official licensing.", path: "/api/bootstrap/approve/" + staged["id"].text)
                            }
                        }
                    }
                    NavigationLink("Permanently close initial import") {
                        ReasonScreen(title: "Close initial import", detail: "This permanently closes the one-time initial catalog import.", path: "/api/bootstrap/\(batch["id"].text)/close", destructive: true, requiresReason: false)
                    }
                } else {
                    Text("The initial import is closed.")
                }
            }
        }.navigationTitle("Initial catalog import")
    }
}
