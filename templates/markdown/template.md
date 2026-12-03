{{~ ## Markdown issue. Data is pre-escaped for Markdown. ## ~}}
{{~
func source_line(note)
  $parts = []
  for $s in note.sources
    if $s.url
      $parts = $parts | array.add ("[" + $s.name + "](" + $s.url + "), " + $s.time)
    else
      $parts = $parts | array.add ($s.name + ", " + $s.time)
    end
  end
  $label = labels.source
  if note.source_count > 1
    $label = labels.sources
  end
  ret $label + ": " + ($parts | array.join "; ")
end
~}}
{{~ func note_block(note) ~}}
### {{ note.title }}

{{~ for p in note.paragraphs ~}}
{{ p }}

{{~ end ~}}
{{~ if note.source_count > 0 ~}}
*{{ source_line note }}*

{{~ end ~}}
{{~ end ~}}
# {{ issue.publication }} — {{ issue.date }}

{{ issue.number_text }} · {{ labels.period }}: {{ issue.period }}

{{~ if issue.lead ~}}
## {{ labels.lead }}

{{~ note_block issue.lead ~}}
{{~ end ~}}
{{~ for section in issue.sections ~}}
## {{ section.rubric }}

{{~ for note in section.notes ~}}
{{~ note_block note ~}}
{{~ end ~}}
{{~ end ~}}
{{~ if issue.is_empty ~}}
{{ labels.empty }}

{{~ end ~}}
---

{{~ if issue.stats.line != "" ~}}
{{ issue.stats.line }}

{{~ end ~}}
{{ if issue.editor_model }}{{ labels.editor }} — {{ issue.editor_model }}. {{ if issue.triage_model }}{{ labels.triage }} — {{ issue.triage_model }}. {{ end }}{{ end }}{{ labels.generated_by }}
