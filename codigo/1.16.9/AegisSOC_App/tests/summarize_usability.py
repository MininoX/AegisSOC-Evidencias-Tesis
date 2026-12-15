#!/usr/bin/env python3
"""Score actual pseudonymized SUS responses; never fills missing responses.

Scoring reference: https://pmc.ncbi.nlm.nih.gov/articles/PMC7773510/
The study's sample size and median >=68 threshold come from the AegisSOC thesis.
"""
import argparse
import datetime
import json
import math
import pathlib
import statistics

TASKS = ('locate_incident', 'identify_asset_sources', 'review_history', 'filter_events')


def summarize(data):
    participants = data.get('participants', [])
    if not isinstance(participants, list) or not 5 <= len(participants) <= 8:
        raise ValueError('Se requieren entre 5 y 8 participantes reales según el protocolo.')
    if not isinstance(data.get('questionnaire_version'), str) or not data['questionnaire_version'].strip():
        raise ValueError('Registra la versión del cuestionario SUS aplicado.')
    seen = set()
    scores = []
    tasks = {key: {'completed': 0, 'durations_seconds': []} for key in TASKS}
    for person in participants:
        code = person.get('id')
        if not isinstance(code, str) or not code.strip() or code in seen:
            raise ValueError('Cada participante necesita un código único, sin nombre personal.')
        seen.add(code)
        if person.get('consent') is not True:
            raise ValueError(f'{code}: falta consentimiento.')
        responses = person.get('sus', [])
        if not isinstance(responses, list) or len(responses) != 10 or any(type(r) is not int or not 1 <= r <= 5 for r in responses):
            raise ValueError(f'{code}: SUS requiere diez respuestas enteras de 1 a 5, en orden original.')
        score = 2.5 * sum(r - 1 if i % 2 == 0 else 5 - r for i, r in enumerate(responses))
        scores.append({'id': code, 'score': score})
        for key in TASKS:
            task = person.get('tasks', {}).get(key, {})
            duration = task.get('seconds')
            if type(task.get('completed')) is not bool or type(duration) not in (int, float) or not math.isfinite(duration) or duration < 0:
                raise ValueError(f'{code}: registra resultado y duración válida de la tarea {key}.')
            tasks[key]['completed'] += int(task['completed'])
            tasks[key]['durations_seconds'].append(duration)
    median = statistics.median(s['score'] for s in scores)
    return {'generated_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
            'participants': len(scores), 'questionnaire_version': data['questionnaire_version'],
            'scores': scores, 'median_sus': median, 'threshold': 68, 'meets_usability_threshold': median >= 68,
            'tasks': {key: {'completed': value['completed'], 'total': len(scores),
                            'median_seconds': statistics.median(value['durations_seconds'])} for key, value in tasks.items()},
            'scope': 'Usabilidad de la muestra; no acredita latencia, correlación ni las cinco herramientas.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('input', type=pathlib.Path)
    parser.add_argument('--output', type=pathlib.Path, required=True)
    args = parser.parse_args()
    try:
        result = summarize(json.loads(args.input.read_text()))
    except (ValueError, TypeError, AttributeError) as error:
        parser.exit(2, str(error) + '\n')
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + '\n')
    print(f"SUS mediana: {result['median_sus']}; n={result['participants']}; umbral cumplido: {result['meets_usability_threshold']}")


if __name__ == '__main__':
    main()
