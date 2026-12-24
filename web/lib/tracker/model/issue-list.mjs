// The twin of src/Ample.Tracker/Model/IssueList.cs: the same names, the same order of work, the same bits.
import { TrackerSeverity, trackerIssue } from './enums.mjs';

// Collects what is wrong, at most so many; the last one says that there is more.
export class IssueList {
  most = 0;
  items = [];
  errors = 0;

  // A list of at most so many issues.
  constructor(most) {
    this.most = Math.max(2, most);
  }

  // An issue that is made already.
  put(issue) {
    if (issue.severity === TrackerSeverity.Error) this.errors++;
    if (this.items.length < this.most - 1) this.items.push(issue);
    else if (this.items.length === this.most - 1) {
      this.items.push(trackerIssue(issue.code, issue.severity, `${issue.message} (and more: the list ends here)`, issue.place,
        issue.fix));
    }
  }

  // Something that stops the work.
  error(code, message, place, fix = null) { this.put(trackerIssue(code, TrackerSeverity.Error, message, place, fix)); }

  // Something that is different from what the maker meant.
  warn(code, message, place, fix = null) { this.put(trackerIssue(code, TrackerSeverity.Warning, message, place, fix)); }

  // Something good to know.
  note(code, message, place, fix = null) { this.put(trackerIssue(code, TrackerSeverity.Info, message, place, fix)); }
}
