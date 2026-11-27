import { useState } from 'react';
import { Code2, ExternalLink } from 'lucide-react';
import { INFO_DOCS_BY_LANGUAGE, LANGUAGE_LABELS } from '../data/infoDocs';
import { Language } from '../types/game';

interface InfoWindowProps {
  selectedLanguage: Language;
  onChangeLanguage: (lang: Language) => void;
  onLoadExampleInEditor: (fileName: string, language: Language, code: string) => void;
  onOpenLinuxGuide: () => void;
}

const LANGUAGES: Language[] = ['python', 'java', 'r', 'sql'];

export function InfoWindow({
  selectedLanguage,
  onChangeLanguage,
  onLoadExampleInEditor,
  onOpenLinuxGuide,
}: InfoWindowProps) {
  const [activeTopicId, setActiveTopicId] = useState<string>('getting-started');
  const topics = INFO_DOCS_BY_LANGUAGE[selectedLanguage];
  const activeTopic = topics.find((t) => t.id === activeTopicId) ?? topics[0];
  const langMeta = LANGUAGE_LABELS[selectedLanguage];

  return (
    <div className="flex-1 min-h-0 flex flex-col bg-[#121821] text-slate-100" data-testid="info-window">
      {/* Explicit Language Version Selector Bar */}
      <div className="px-4 py-2.5 border-b border-slate-800 bg-[#161E29] flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2.5">
          <span className="text-xs font-medium text-slate-400 whitespace-nowrap">
            Info Language Version:
          </span>
          <div
            className="flex items-center gap-1 p-0.5 bg-[#0E141B] rounded-md border border-slate-800"
            role="tablist"
            aria-label="Info documentation language version"
          >
            {LANGUAGES.map((lang) => (
              <button
                key={lang}
                type="button"
                role="tab"
                aria-selected={selectedLanguage === lang}
                onClick={() => onChangeLanguage(lang)}
                className={`px-3 py-1 text-xs font-semibold rounded transition-colors cursor-pointer whitespace-nowrap ${
                  selectedLanguage === lang
                    ? 'bg-[#F6821F] text-white'
                    : 'text-slate-400 hover:text-slate-100'
                }`}
              >
                {LANGUAGE_LABELS[lang].name} ({LANGUAGE_LABELS[lang].ext})
              </button>
            ))}
          </div>
        </div>

        <button
          type="button"
          onClick={onOpenLinuxGuide}
          className="inline-flex items-center gap-1.5 text-xs font-medium text-sky-400 hover:text-sky-300 cursor-pointer whitespace-nowrap"
        >
          <ExternalLink className="w-3.5 h-3.5" />
          Linux / Omarchy External Editor Guide
        </button>
      </div>

      {/* Split Sidebar Topics + Documentation Reader */}
      <div className="flex-1 min-h-0 flex overflow-hidden">
        <aside className="w-44 shrink-0 border-r border-slate-800 bg-[#141B25] p-2 space-y-1 overflow-y-auto">
          {topics.map((topic) => {
            const active = topic.id === activeTopic.id;
            return (
              <button
                key={topic.id}
                type="button"
                onClick={() => setActiveTopicId(topic.id)}
                className={`w-full text-left px-2.5 py-2 rounded text-xs font-medium transition-colors cursor-pointer ${
                  active
                    ? 'bg-slate-800 text-white'
                    : 'text-slate-400 hover:text-slate-200 hover:bg-slate-800/40'
                }`}
              >
                {topic.title}
              </button>
            );
          })}
        </aside>

        <div className="flex-1 min-w-0 overflow-y-auto p-5 space-y-5">
          <div>
            <div className="text-xs font-mono text-[#F6821F]">
              {langMeta.name} Reference · {langMeta.ext}
            </div>
            <h3 className="font-display text-lg font-bold text-white mt-1">
              {activeTopic.title}
            </h3>
            <p className="text-sm text-slate-300 mt-1 leading-relaxed">
              {activeTopic.summary}
            </p>
          </div>

          {activeTopic.sections.map((sec, idx) => (
            <div key={idx} className="space-y-2.5 pt-3 border-t border-slate-800/80">
              <div className="flex items-center justify-between gap-2">
                <h4 className="font-display text-sm font-semibold text-slate-100">
                  {sec.heading}
                </h4>
                {sec.code && sec.exampleFileName && (
                  <button
                    type="button"
                    onClick={() =>
                      onLoadExampleInEditor(sec.exampleFileName!, selectedLanguage, sec.code!)
                    }
                    className="inline-flex items-center gap-1.5 px-2.5 py-1 text-xs font-medium text-white bg-slate-800 hover:bg-[#F6821F] rounded transition-colors cursor-pointer whitespace-nowrap"
                  >
                    <Code2 className="w-3.5 h-3.5" />
                    Load Example in Editor
                  </button>
                )}
              </div>

              <p className="text-xs text-slate-300 leading-relaxed">{sec.body}</p>

              {sec.code && (
                <pre className="p-3 rounded-md bg-[#0B1016] border border-slate-800 font-mono text-xs text-slate-200 overflow-x-auto leading-relaxed">
                  <code>{sec.code}</code>
                </pre>
              )}
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}
