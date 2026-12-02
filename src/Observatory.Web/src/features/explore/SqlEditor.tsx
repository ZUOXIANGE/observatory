import { useEffect, useRef } from "react";
import { basicSetup } from "codemirror";
import { Compartment, EditorState } from "@codemirror/state";
import { EditorView, keymap, placeholder } from "@codemirror/view";
import { PostgreSQL, sql, type SQLNamespace } from "@codemirror/lang-sql";

const monoFont = '"Cascadia Code", "SFMono-Regular", Consolas, monospace';

const editorTheme = EditorView.theme({
  "&": {
    fontSize: "13px",
    backgroundColor: "#fffdf8",
  },
  "&.cm-focused": {
    outline: "none",
  },
  ".cm-scroller": {
    fontFamily: monoFont,
    lineHeight: "1.65",
    maxHeight: "420px",
    overflow: "auto",
  },
  ".cm-content": {
    minHeight: "160px",
    padding: "10px 0",
    caretColor: "#2f7565",
  },
  ".cm-gutters": {
    backgroundColor: "#faf8f1",
    color: "#9aa39d",
    border: "none",
  },
  ".cm-activeLine": {
    backgroundColor: "#f4f1e7",
  },
  ".cm-activeLineGutter": {
    backgroundColor: "#f4f1e7",
    color: "#2f7565",
  },
  ".cm-selectionBackground, &.cm-focused .cm-selectionBackground": {
    backgroundColor: "#d8e6df !important",
  },
  ".cm-tooltip": {
    border: "1px solid #d8d2c4",
    borderRadius: "6px",
    backgroundColor: "#fffdf8",
  },
  ".cm-tooltip-autocomplete > ul > li[aria-selected]": {
    backgroundColor: "#e6f0eb",
    color: "#1f4c41",
  },
  ".cm-placeholder": {
    color: "#a09a8c",
  },
});

export function SqlEditor({
  value,
  schema,
  onChange,
  onExecute,
}: {
  value: string;
  schema: Record<string, string[]>;
  onChange: (value: string) => void;
  onExecute: () => void;
}) {
  const hostRef = useRef<HTMLDivElement | null>(null);
  const viewRef = useRef<EditorView | null>(null);
  const compartmentRef = useRef<Compartment | null>(null);
  const onChangeRef = useRef(onChange);
  const onExecuteRef = useRef(onExecute);
  const initialValueRef = useRef(value);
  const initialSchemaRef = useRef(schema);

  useEffect(() => {
    onChangeRef.current = onChange;
    onExecuteRef.current = onExecute;
  }, [onChange, onExecute]);

  useEffect(() => {
    if (!hostRef.current) {
      return;
    }
    const compartment = new Compartment();
    compartmentRef.current = compartment;
    const view = new EditorView({
      state: EditorState.create({
        doc: initialValueRef.current,
        extensions: [
          keymap.of([
            {
              key: "Mod-Enter",
              run: () => {
                onExecuteRef.current();
                return true;
              },
            },
          ]),
          basicSetup,
          compartment.of(buildLanguage(initialSchemaRef.current)),
          EditorView.lineWrapping,
          editorTheme,
          placeholder("输入当前租户只读 SQL，Ctrl/⌘ + Enter 执行"),
          EditorView.updateListener.of((update) => {
            if (update.docChanged) {
              onChangeRef.current(update.state.doc.toString());
            }
          }),
        ],
      }),
      parent: hostRef.current,
    });
    viewRef.current = view;
    return () => {
      view.destroy();
      viewRef.current = null;
      compartmentRef.current = null;
    };
  }, []);

  useEffect(() => {
    const view = viewRef.current;
    if (!view) {
      return;
    }
    const current = view.state.doc.toString();
    if (current !== value) {
      view.dispatch({
        changes: { from: 0, to: current.length, insert: value },
      });
    }
  }, [value]);

  useEffect(() => {
    const view = viewRef.current;
    const compartment = compartmentRef.current;
    if (!view || !compartment) {
      return;
    }
    view.dispatch({ effects: compartment.reconfigure(buildLanguage(schema)) });
  }, [schema]);

  return <div ref={hostRef} aria-label="SQL 查询编辑器" />;
}

function buildLanguage(schema: Record<string, string[]>) {
  return sql({
    dialect: PostgreSQL,
    schema: schema as SQLNamespace,
    upperCaseKeywords: true,
  });
}
