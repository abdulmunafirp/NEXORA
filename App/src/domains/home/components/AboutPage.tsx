import { ABOUT } from '../models/homeContent';

const paragraphs = (texts: readonly string[]) => texts.map((text) => <p key={text}>{text}</p>);

/** About: opens with centred text above a wide picture, as page 7 of the brand guide; mission, vision and founder follow. */
export function AboutPage() {
  return (
    <section aria-label={ABOUT.title} className="home-about">
      <div className="home-about-text">
        <h2>{ABOUT.title}</h2>
        <p className="home-about-lead">{ABOUT.lead}</p>
        {paragraphs(ABOUT.company)}
      </div>
      <img src={ABOUT.image} alt="Woman with a blue feather band, seen from behind, before golden jewelled ornaments" width={2048} height={1152} fetchPriority="low" className="home-about-photo" />
      <div className="home-about-goals">
        {ABOUT.goals.map(({ title, text }) => <div key={title}><h3>{title}</h3><p>{text}</p></div>)}
      </div>
      <div className="home-about-founder">
        <h3>{ABOUT.founder.title}</h3>
        {paragraphs(ABOUT.founder.paragraphs)}
      </div>
    </section>
  );
}
