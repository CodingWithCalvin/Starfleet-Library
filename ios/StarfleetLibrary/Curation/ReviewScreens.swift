import SwiftUI

struct ReviewScreen: View {
    let mine: Bool
    @EnvironmentObject private var session: LibrarySession
    @State private var lastApprovedTitle: String?
    @State private var approvalConflict = ""

    var body: some View {
        CurationContent(path: "/api/proposals", query: ["mine": mine ? "true" : "false"]) { proposals in
            List {
                if !approvalConflict.isEmpty {
                    CurationNotice(message: approvalConflict)
                } else if let lastApprovedTitle {
                    Label("Approved “\(lastApprovedTitle)” as administrator.", systemImage: "checkmark.circle")
                }
                Section(mine ? "Your submissions" : "Awaiting approval") {
                    if proposals.items.isEmpty { Text("No submissions to show.").foregroundStyle(.secondary) }
                    ForEach(proposals.items, id: \.recordID) { row in
                        let detail = NavigationLink { ProposalScreen(id: row["id"].text) } label: {
                            VStack(alignment: .leading, spacing: 4) {
                                Text(row["metadata"]["title"].text).font(.headline)
                                if !row["targetEditionId"].isNull { Label(EditionLinkLabels.heading(for: row["state"].int), systemImage: "link").font(.caption) }
                                if !row["coverEditionId"].isNull { Label("Featured cover", systemImage: "photo").font(.caption) }
                                Text([CurationLabels.display("format", row["metadata"]["format"]), CurationLabels.choice(CurationLabels.states, row["state"])].joined(separator: " · "))
                                Text(row["state"].int == 1 ? CurationLabels.approval(row["approvalSource"].text) : "\(row["approvals"].int) of \(row["requiredApprovals"].int) approvals")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        if session.isAdmin && row["state"] == .number(0) {
                            VStack(alignment: .leading, spacing: 8) {
                                detail.buttonStyle(.plain)
                                let title = row["metadata"]["title"].text
                                let label = adminApprovalLabel(link: !row["targetEditionId"].isNull, cover: !row["coverEditionId"].isNull,
                                                               newBook: row["baseVersion"].int == 0)
                                AdminProposalApproval(id: row.recordID, label: label, onConflict: { message in
                                    approvalConflict = "“\(title)” · \(message)"
                                }) {
                                    approvalConflict = ""
                                    lastApprovedTitle = title
                                }
                            }
                        } else {
                            detail
                        }
                    }
                }
                if !mine {
                    Section("Spreadsheet validation") {
                        CurationContent(path: "/api/spreadsheet-imports/validation") { rows in
                            let listed = Set(proposals.items.map { $0["id"].text })
                            let queue = rows.items.filter { $0["status"].text == "queued" || !listed.contains($0["proposalId"].text) }
                            if queue.isEmpty { Text("No spreadsheet entries need validation.").foregroundStyle(.secondary) }
                            ForEach(queue, id: \.recordID) { row in
                                NavigationLink {
                                    if row["status"].text == "pending" {
                                        ProposalScreen(id: row["proposalId"].text)
                                    } else {
                                        SpreadsheetValidationScreen(row: row)
                                    }
                                } label: {
                                    VStack(alignment: .leading) {
                                        Text(row["title"].text.isEmpty ? row["isbn"].text : row["title"].text)
                                        Text(CurationLabels.display("authors", row["authors"])).font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        .navigationTitle(mine ? "My Submissions" : "Review Submissions")
        .toolbar { NavigationLink { DefinitionEditor() } label: { Label("Submit A Book", systemImage: "plus") } }
    }
}

private func adminApprovalLabel(link: Bool, cover: Bool, newBook: Bool) -> String {
    if link && cover { return "Approve edition link and featured cover" }
    if link { return "Approve edition link" }
    if cover { return "Approve featured cover" }
    return newBook ? "Approve new book" : "Approve revision"
}

extension LibrarySession {
    func approveProposalAsAdministrator(_ id: String) async throws {
        do {
            _ = try await post("/api/admin/proposals/\(id)/approve")
        } catch let error as APIError where error.status == 409 {
            changed()
            throw error
        }
        changed()
    }
}

private struct AdminProposalApproval: View {
    @EnvironmentObject private var session: LibrarySession
    let id: String
    let label: String
    var onConflict: ((String) -> Void)? = nil
    var onApproved: () -> Void = {}
    @State private var approved = false

    var body: some View {
        if approved {
            Label("Approved by administrator", systemImage: "checkmark.circle")
        } else {
            CurationAction(title: label) {
                do {
                    try await session.approveProposalAsAdministrator(id)
                    approved = true
                    onApproved()
                } catch let error as APIError where error.status == 409 {
                    guard let onConflict else { throw error }
                    onConflict(error.localizedDescription)
                }
            }
            .buttonStyle(.bordered)
            .accessibilityHint("Publish this submission as an administrator.")
        }
    }
}

struct ProposalScreen: View {
    let id: String
    var body: some View {
        CurationContent(path: "/api/proposals/" + id) { proposal in
            ProposalDetail(proposal: proposal)
        }
        .navigationBarTitleDisplayMode(.inline)
    }
}

private struct ProposalDetail: View {
    @EnvironmentObject private var session: LibrarySession
    let proposal: JSON
    @State private var license = false
    @State private var verified = false
    @State private var confirmsLink = false
    @State private var confirmsCover = false
    @State private var comment = ""
    @StateObject private var reviewFeedback = AccountFeedback()
    @State private var publisherDirectory: CatalogPublishers?
    private var id: String { proposal["id"].text }
    private var metadata: JSON { proposal["metadata"] }
    private var mine: Bool { proposal["submitterId"].text == session.member["id"].text }
    private var pending: Bool { proposal["state"].int == 0 }
    private var work: ProposalWorkReview { ProposalWorkReview(proposal) }
    private var isLink: Bool { work.linksEditions }
    private var changesCover: Bool { work.changesCover }
    private var approvalLabel: String {
        if isLink && changesCover { return "Approve edition link and featured cover" }
        if isLink { return "Approve edition link" }
        return changesCover ? "Approve featured cover" : "Approve this revision"
    }

    var body: some View {
        List {
            Section {
                Text(metadata["title"].text).font(.title2.bold())
                if proposal["state"].int == 1 {
                    Text(CurationLabels.approval(proposal["approvalSource"].text))
                } else {
                    Text("\(CurationLabels.choice(CurationLabels.states, proposal["state"])) · \(proposal["reviews"].items.filter { $0["approve"].flag }.count) of 3 approvals")
                }
            }

            if pending && session.isAdmin {
                Section("Administrator decision") {
                    if !proposal["withdrawn"].flag && !work.linkStale && !work.coverStale && proposal["baseVersion"].int == proposal["current"]["version"].int {
                        AdminProposalApproval(id: id, label: adminApprovalLabel(link: isLink, cover: changesCover,
                                                                             newBook: proposal["baseVersion"].int == 0))
                    }
                    NavigationLink("Reject Submission") {
                        ReasonScreen(title: "Reject Submission", detail: "Explain the issue to the contributor.", path: "/api/admin/proposals/\(id)/reject", destructive: true)
                    }
                }
            }

            if let summary = work.summary {
                if isLink {
                    Section {
                        Text(summary)
                        if let note = work.existingLinksNote { Text(note).font(.footnote).foregroundStyle(.secondary) }
                    }
                } else {
                    Section(work.heading) { Text(summary) }
                }
            }
            if isLink {
                Section(work.editionLabels.first) { EditionLinkFacts(metadata: metadata) }
                Section(work.editionLabels.second) {
                    if !work.link["targetEdition"].isNull {
                        EditionLinkFacts(metadata: work.link["targetEdition"]["metadata"])
                    }
                    if pending && work.linkStale {
                        Text("One of these editions changed. This link requires a new proposal using the current editions.")
                            .foregroundStyle(.secondary)
                    }
                }
            } else if !changesCover {
                let comparison = ProposalMetadataReview(proposal: proposal)
                Section(comparison.heading) {
                    if pending, comparison.fields.contains(where: { $0.id == "publisher" }), let directory = publisherDirectory, !metadata["publisher"].text.isEmpty,
                       !directory.isApproved(metadata["publisher"].text) {
                        VStack(alignment: .leading, spacing: 4) {
                            Label("Proposed publisher", systemImage: "building.2").font(.headline)
                            Text("Approval adds “\(directory.preferredName(for: metadata["publisher"].text))” to the publisher list.")
                                .font(.subheadline)
                        }
                    }
                    ProposalMetadataRows(review: comparison, title: metadata["title"].text)
                }
            }
            if changesCover {
                FeaturedCoverComparison(change: work.cover, approved: work.state == 1)
                if pending && work.coverStale {
                    Text("The cover or edition changed. Submit a new proposal with the current artwork.").foregroundStyle(.secondary)
                }
            }
            if proposal["baseVersion"].int == 0 && !isLink && !changesCover && !proposal["relatedEditions"].items.isEmpty {
                Section("Other editions of this work") {
                    ForEach(proposal["relatedEditions"].items, id: \.recordID) { edition in
                        NavigationLink {
                            CatalogBookScreen(id: edition["id"].text, edition: edition)
                        } label: {
                            VStack(alignment: .leading) {
                                Text(edition["metadata"]["title"].text)
                                Text([CurationLabels.display("format", edition["metadata"]["format"]), edition["metadata"]["isbn"].text].joined(separator: " · ")).font(.caption)
                            }
                        }
                    }
                }
            }
            if pending && !mine {
                Section("Community review") {
                    if session.isAdmin {
                        DisclosureGroup("Review as a community member") { communityControls }
                    } else {
                        communityControls
                    }
                }
            }
            if pending && mine && !isLink && !changesCover {
                Section {
                    NavigationLink("Revise Submission") { DefinitionEditor(proposal: proposal) }
                } footer: { Text("Submitting a revision restarts community voting.") }
            }
            if proposal["state"].int == 1 && !proposal["current"].isNull && !proposal["withdrawn"].flag {
                NavigationLink("View Approved Edition") { CatalogBookScreen(id: proposal["current"]["id"].text, edition: proposal["current"]) }
                NavigationLink("Revision History") { HistoryScreen(editionID: proposal["editionId"].text) }
            }
            Section("Reviews") {
                if proposal["reviews"].items.isEmpty { Text("No community reviews.").foregroundStyle(.secondary) }
                ForEach(proposal["reviews"].items, id: \.self) { review in
                    VStack(alignment: .leading, spacing: 4) {
                        CurationPerson(name: review["displayName"].text, avatar: review["avatarUrl"].text)
                        Text(review["approve"].flag ? "Approved" : "Correction requested").font(.caption)
                        if !review["comment"].text.isEmpty { Text(review["comment"].text) }
                    }
                }
                ForEach(proposal["decisions"].items, id: \.self) { decision in
                    LabeledContent("Administrator decision", value: decision["reason"].text)
                }
            }
            NavigationLink("Report A Problem") { ReportScreen(subjectID: id, isProposal: true) }
        }
        .navigationTitle(isLink ? work.heading : "Submission")
        .task(id: pending) {
            guard pending, !isLink, !changesCover, !metadata["publisher"].text.isEmpty else { return }
            if let response = try? await session.get("/api/catalog/publishers"), !Task.isCancelled {
                publisherDirectory = try? CatalogPublishers(response)
            }
        }
    }

    @ViewBuilder private var communityControls: some View {
        Toggle("I verified this is an officially licensed Star Trek publication.", isOn: $license)
            .onChange(of: license) { _, _ in reviewFeedback.clear("confirmsLicense") }
        reviewFeedback.feedback("confirmsLicense")
        Toggle("I checked the edition, ISBN, format, artwork, and metadata.", isOn: $verified)
            .onChange(of: verified) { _, _ in reviewFeedback.clear("confirmsMetadata") }
        reviewFeedback.feedback("confirmsMetadata")
        if isLink {
            Toggle("I verified these are two editions of the same book or comic.", isOn: $confirmsLink)
                .onChange(of: confirmsLink) { _, _ in reviewFeedback.clear("confirmsWorkLink") }
            reviewFeedback.feedback("confirmsWorkLink")
        }
        if changesCover {
            Toggle("I verified this artwork should be the featured cover for this work.", isOn: $confirmsCover)
                .onChange(of: confirmsCover) { _, _ in reviewFeedback.clear("confirmsWorkCover") }
            reviewFeedback.feedback("confirmsWorkCover")
        }
        TextField("Review notes (optional for approval)", text: $comment, axis: .vertical).lineLimit(2...6)
            .onChange(of: comment) { _, _ in reviewFeedback.clear("comment") }
        reviewFeedback.feedback("comment")
        Button(approvalLabel) { reviewFeedback.run("vote") { try await vote(true) } }
            .disabled(!license || !verified || !work.allowsApproval(linkConfirmed: confirmsLink, coverConfirmed: confirmsCover)
                || reviewFeedback.active != nil)
        Button("Request a correction") { reviewFeedback.run("vote") { try await vote(false) } }
            .disabled(comment.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || reviewFeedback.active != nil)
        reviewFeedback.feedback("vote")
    }
    private func vote(_ approve: Bool) async throws {
        var fields: [String: JSON] = [
            "approve": .bool(approve), "confirmsLicense": .bool(license),
            "confirmsMetadata": .bool(verified), "comment": .string(comment)
        ]
        if approve { fields.merge(work.confirmationFields(linkConfirmed: confirmsLink, coverConfirmed: confirmsCover)) { _, new in new } }
        _ = try await session.post("/api/proposals/\(id)/review", .object(fields))
        session.changed()
        comment = ""
    }
}

struct ReportScreen: View {
    let subjectID: String
    let isProposal: Bool
    var body: some View {
        ReasonScreen(title: "Report A Problem", detail: "Describe the licensing, metadata, or artwork concern for an administrator to review.", path: "/api/reports",
                     fields: ["subjectId": .string(subjectID), "isProposal": .bool(isProposal)])
    }
}

struct HistoryScreen: View {
    @EnvironmentObject private var session: LibrarySession
    let editionID: String
    var body: some View {
        CurationContent(path: "/api/catalog/\(editionID)/history") { revisions in
            List {
                if revisions.items.isEmpty { Text("No published revisions.") }
                ForEach(revisions.items, id: \.recordID) { row in
                    Section("Revision \(row["version"].int)") {
                        if !row["targetEditionId"].isNull { Label("Editions linked", systemImage: "link") }
                        if !row["coverEditionId"].isNull { Label("Featured cover", systemImage: "photo") }
                        CurationPerson(name: row["contributor"].text, avatar: row["avatarUrl"].text)
                        Text(CurationLabels.approval(row["approvalSource"].text)).font(.subheadline)
                        Text(CurationLabels.date(row["submittedAt"])).font(.caption)
                        if session.isSignedIn {
                            NavigationLink("View Reviewed Changes") { ProposalScreen(id: row.recordID) }
                        } else if row["targetEditionId"].isNull && row["coverEditionId"].isNull {
                            DisclosureGroup("Published edition details") {
                                ProposalMetadataRows(review: ProposalMetadataReview(metadata: row["metadata"], baseVersion: 0, baseline: nil),
                                                     title: row["metadata"]["title"].text)
                            }
                        }
                    }
                }
            }
        }.navigationTitle("Revision History")
    }
}

private struct SpreadsheetValidationScreen: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let row: JSON
    @State private var query: String
    @State private var matches: [JSON] = []
    @State private var searched = false
    init(row: JSON) {
        self.row = row
        _query = State(initialValue: row["isbn"].text.isEmpty ? row["title"].text : row["isbn"].text)
    }
    private var path: String { "/api/spreadsheet-imports/validation/" + row["id"].text }
    var body: some View {
        List {
            Section("Spreadsheet entry") {
                ForEach(["title", "authors", "isbn", "format", "kind"], id: \.self) { key in
                    LabeledContent(CurationLabels.labels[key] ?? key, value: CurationLabels.display(key, row[key]))
                }
                NavigationLink("Prepare A Definition") { DefinitionEditor(validationRow: row) }
            }
            if session.isAdmin {
                Section("Match an approved edition") {
                    TextField("Title, author or ISBN", text: $query).onChange(of: query) { _, _ in matches = []; searched = false }
                    CurationAction(title: "Search", disabled: query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty) {
                        let term = query
                        let result = try await session.get("/api/catalog", query: ["q": term])
                        guard term == query else { return }
                        matches = result["editions"].items.filter { edition in
                            let m = edition["metadata"]
                            return (row["isbn"].text.isEmpty || row["isbn"] == m["isbn"]) &&
                                (row["format"].isNull || row["format"] == m["format"]) && (row["kind"].isNull || row["kind"] == m["kind"])
                        }
                        searched = true
                    }
                    if searched && matches.isEmpty { Text("No approved editions match these details.") }
                    ForEach(matches, id: \.recordID) { edition in
                        NavigationLink {
                            List {
                                MetadataRows(metadata: edition["metadata"])
                                MatchEditionButton(row: row, edition: edition) { dismiss() }
                            }.navigationTitle("Confirm Edition Match")
                        } label: {
                            VStack(alignment: .leading) {
                                Text(edition["metadata"]["title"].text)
                                Text(CurationLabels.display("format", edition["metadata"]["format"])).font(.caption)
                            }
                        }
                    }
                }
                NavigationLink("Decline Entry") {
                    ReasonScreen(title: "Decline Spreadsheet Entry", detail: "The reason will appear in the uploader’s import history.", path: path + "/reject", destructive: true)
                }
            }
        }.navigationTitle("Validate Edition")
    }
}

private struct MatchEditionButton: View {
    @EnvironmentObject private var session: LibrarySession
    @Environment(\.dismiss) private var dismiss
    let row: JSON
    let edition: JSON
    let onMatched: () -> Void
    var body: some View {
        CurationAction(title: "Use this approved edition") {
            _ = try await session.post("/api/spreadsheet-imports/validation/\(row["id"].text)/match", .object(["editionId": edition["id"]]))
            session.changed()
            dismiss()
            onMatched()
        }
    }
}
